# Capturing a CPFlight panel's traffic

Some CPFlight devices (radio panels, EFIS, audio, CDU, the overhead panels) are not owned by the developers, so their
protocol can only be worked out from a recording made by someone who has one. A panel can be set to **capture**: everything
the panel and MobiFlight say to each other is also written to a text file, together with notes that say what the owner was
doing. The owner reads the file and sends it in. Nothing is uploaded by the program.

Status: the recording and the dialog controls (checkbox, note box, Mark and Open capture folder buttons) are in place.
The guided checklist, which suggests the actions to perform, comes with the next step.

## How the owner uses it

1. Open **CPFlight panels**, tick **Capture traffic** on the panel row and press **Apply changes**. MobiFlight restarts
   its controllers and the panel reconnects with the recording on.
2. The **Capturing traffic** section appears under the list. Next to the panel name it shows **Recording to
   <file name>** (in red) once the capture file is open, or **Waiting for the panel to connect** until then.
3. Do one thing with the panel (turn a knob, press a button, flip a switch), type what you did in the note box, for
   example `turned the NAV1 standby knob right three clicks`, and press **Mark** (or Enter). The note is written to the
   file at that moment, so the traffic just before it belongs to the action. Wait a second between actions.
4. Press **Open capture folder** to find the file and send it to the developers. Untick the box and Apply to stop.

The note box is enabled only while the capture is writing. If the capture stops (size limit, disk error) the section
says **Recording stopped**. The dialog asks every 3 seconds which panels are capturing, so the display follows a panel that
connects late; the question is cheap and does not list the serial ports.

## What is written

The files are written to the `CpFlightCaptures` folder, next to MobiFlight's own `log.txt`, one file per start of
MobiFlight, named `cpflight-capture_<model>-<panel name>_<date>_<time>.log` (UTC). The panel name is the one chosen when the panel was added
(for example `CAPT` and `FO` for two CDUs on TCP/IP): the file holds no address, so the name is what tells two panels of
one model apart. Name them clearly before you send captures in. Capturing is off unless the panel's `CaptureTraffic`
setting is on, and the size of a file is limited to 20 MiB: the capture then stops with a last line that says so, and the
panel keeps working.

```
# CPFlight capture, written by MobiFlight <version>
# Times are UTC (HH:mm:ss.fff). PANEL->HOST: bytes the panel sent. HOST->PANEL: bytes MobiFlight sent. NUL is shown as \0.
# ...
# Model: MCP737PRO   Connection: serial, 38400 baud   Started: 2026-12-27 12:00:00Z
# Panel: MCP737PRO 1
12:00:00.012 INFO Connection opened.
12:00:00.020 HOST->PANEL 51-30-30-31-00 |Q001\0|
12:00:00.055 PANEL->HOST 4B-43-50-46-00 |KCPF\0|
12:00:05.610 PANEL->HOST 43-48-49-41-56-45-30-30-30-30-30-30-30-00 |CHIAVE0000000\0|
12:00:05.700 INFO Panel ready: model MCP737PRO, firmware 117, modules: EFI1 EFI2 NAV1 M_NAV1; unknown ids: ZZZ9.
12:00:30.100 MARK turned the NAV1 standby knob right three clicks
```

| Line | Meaning |
|---|---|
| `PANEL->HOST`, `HOST->PANEL` | One chunk of bytes in each direction: hexadecimal, then the same bytes as text (`\0` is the NUL that ends a message, other unprintable bytes are dots). A message may be split over several lines. |
| `INFO` | What the program learned or did: the connection opened or closed, the panel's model, firmware and module list. |
| `MARK` | A note by the owner: what was being done with the panel at that moment. |

## What is never written

- **The serial number.** The text after `CHIAVE` is replaced by zeroes before anything is written, also when the number
  arrives in several pieces.
- The COM port, host name or IP address, the Windows user name and folder names. The header says only "serial, <baud>"
  or "TCP/IP".
- The text of connection errors (they can name an address); the capture notes only that a step failed.

MobiFlight's own `log.txt` is a different file and can contain these details. Send only the capture file, and read it first.

## Rules for the code

- `CpFlightCaptureWriter` writes the file. No member throws: a failure (disk full, folder not writable) is reported once and
  switches the capture off.
- `CpFlightCapturingTransport` wraps the real transport (serial or TCP/IP) and copies every byte; the session above it
  behaves exactly as without a capture. A TCP/IP transport keeps its background open.
- Anything that reaches `Info` or `Mark` must be free of serial numbers and addresses.
- The dialog sees only the capture file's **name**, never its folder, because the folder path can contain the user's
  name. `Open capture folder` is done by the backend (`CommandOpenCpFlightCaptureFolder`), which creates the folder if
  it does not exist yet.
- A note reaches the writer through `CommandAddCpFlightCaptureMark` (model, name, text), `JoystickManager.AddCpFlightCaptureMark`
  and `CpFlightMcp737.AddCaptureMark`. It returns false, and writes nothing, when the panel is not running or its capture
  has stopped.
