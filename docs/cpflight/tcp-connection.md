# TCP/IP connection (experimental)

The MCP737PRO2 and PRO3 have an Ethernet socket. In the CPFlight panels dialog, a PRO can be added with a host (or IP
address), a TCP port and a connect timeout instead of a COM port. The EL and NG are USB only.

The CDU737PRO is TCP/IP only and speaks another language: see [The Ethernet CDU](#the-ethernet-cdu) below. Everything
up to that section is about the PRO.

## What is assumed

CPFlight has not published the TCP/IP protocol, and nobody has captured it yet. `CpFlightTcpTransport` assumes:

1. MobiFlight is the client: it connects to the address and port of the panel.
2. The panel sends and expects the same ASCII frames as on USB (`Q001`, `KCPF`, `CHIAVE`, `MOD485`, `K...`, `L...`).

CPFlight's own `TestCPflightHardware.exe` reads `TCPIP`, `PORT` and `ETHERNET` from a `CPflight.ini`, uses the Windows
Winsock control and the same message strings as the serial code, which supports assumption 2. It does not show whether it
connects out or listens, so assumption 1 is unproven. The log tells you which step failed if either is wrong.

## What happens, step by step

Each step that works writes one Info line to the MobiFlight log. A step that fails writes one Warn line and MobiFlight
tries again after 3 seconds. The same failure is logged once, not on every retry.

| Step | Works | Fails: the log says |
|---|---|---|
| 1. Resolve | `Resolved <host> to <ip>.` (skipped for an IP address) | `Cannot find the host '<host>'.` |
| 2. Connect | `Connected to <ip>:<port> in N ms.` | `refused the connection` (nothing listens on that port, or another program such as FS_COM holds it), `No answer from <host>:<port> within N s` (wrong IP, panel off, firewall) or `no route` |
| 3. Greeting | the panel answers `Q001` | `Connected to <host>:<port>, but the panel did not answer Q001.` (wrong port, not a CPFlight panel, or another program holds the connection) |
| 4. Identity | `ready on <host>:<port> (model ..., firmware ...)`, a warning if the model differs from the one you picked | |
| 5. State dump | the switch positions are read | `The panel answered but never finished its startup.` |

The connection is made in the background, so a slow or wrong address never freezes MobiFlight. Steps 3 to 5 are the same
code as on USB.

## When the connection drops

A TCP/IP panel that is switched off, unplugged or out of reach is noticed in two ways: the connection is closed by the
other side, or the operating system's keep-alive probes (first after 10 s of silence, then every 3 s, 3 tries) find
nothing there. The log then says `The TCP/IP connection to <host>:<port> closed (panel switched off, cable pulled or
network lost).` MobiFlight reconnects from step 1 after 3 seconds, the same as for a pulled USB cable. If the panel was
left in an old session, the existing recovery sends `K999` and starts again, up to twice, exactly as on USB.

## The Ethernet CDU

The CDU737PRO listens on port 6000. What MobiFlight sends was read from recordings of CPFlight's own software talking to a
stand-in for the CDU, so the format of the screen and the lamps is known. **Nothing has been checked on a real CDU.**

- There is no greeting, no answer to wait for and no keep-alive message: MobiFlight connects, sends the messages of
  `OnConnect`, then the screen and the lamps. Steps 3 to 5 of the table above do not exist.
- A message starts with `!` and ends with `^`. There is no NUL at the end. A character is one byte.
- `Wr01` carries rows 1 to 13 and `Wr14` the scratchpad (row 14), 24 characters a row; `StLD` carries the seven lamps.
- Only what changed is sent. After a lost connection everything is sent again.
- **How the CDU sends its keys has not been recorded.** MobiFlight expects the texts of CPFlight's key list (`pLK11` for a
  press, `rLK11` for the release) and finds them wherever they stand in what arrives. Text that is not a key is written to
  the log, each text once and at most 20 of them, so the first real CDU shows whether this is right.
- The last digit of a key is the side set in the menu of the CDU: 1 for the captain, 2 for the first officer. When keys of the other side
  arrive, the log says once that the side in MobiFlight and in the CDU differ.
- **Reverse text** is shown as normal text: PMDG can mark a character as reverse, but no code for it is known. The bytes of the up and down
  arrows are guesses.
- Colour samples that PMDG draws on its COLORS pages are not in the data it gives to other programs, so no CDU can show them.
- When a config stops, the lamps go off and the screen stays. When MobiFlight closes, the screen is cleared too.

All these texts are in `device.cdu737pro.json`. [adding-a-device.md](adding-a-device.md#a-cdu-with-a-screen) explains the fields.

## Seeing the traffic

Switch MobiFlight's log to **Debug**. Every message received from the panel (`received ...`) and every command sent
(`sent ...`) is then logged. The device serial number (`CHIAVE...`) is masked in the log and must not be pasted anywhere.

## Tests

`TcpTransportTests` runs the transport and the session against a fake panel on the loopback address: connect, refused,
unknown host, frames split across reads, a panel that closes, a panel that never answers `Q001`. The connect timeout
itself needs an unreachable address and is not tested; its message text is.
