# TCP/IP connection (experimental)

The MCP737PRO2 and PRO3 have an Ethernet socket. In the CPFlight panels dialog, a PRO can be added with a host (or IP
address), a TCP port and a connect timeout instead of a COM port. The EL and NG are USB only.

## What is assumed

CPFlight has not published the TCP/IP protocol, and nobody has captured it yet. `TcpCpFlightTransport` assumes:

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

## Seeing the traffic

Switch MobiFlight's log to **Debug**. Every message received from the panel (`received ...`) and every command sent
(`sent ...`) is then logged. The device serial number (`CHIAVE...`) is masked in the log and must not be pasted anywhere.

## Tests

`TcpTransportTests` runs the transport and the session against a fake panel on the loopback address: connect, refused,
unknown host, frames split across reads, a panel that closes, a panel that never answers `Q001`. The connect timeout
itself needs an unreachable address and is not tested; its message text is.
