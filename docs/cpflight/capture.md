# Capturing a CPFlight panel's traffic

Some CPFlight devices (radio panels, EFIS, audio, CDU, the overhead panels) are not owned by the developers, so their
protocol can only be worked out from a recording made by someone who has one. A panel can be set to **capture**: everything
the panel and MobiFlight say to each other is also written to a text file, together with notes that say what the owner was
doing. The owner reads the file and sends it in. Nothing is uploaded by the program.

Status: the recording, the dialog controls (checkbox, note box, Mark and Open capture folder buttons) and the guided
checklist are in place.

## How the owner uses it

1. Open **CPFlight panels**, tick **Capture traffic** on the panel row and press **Apply changes**. MobiFlight restarts
   its controllers and the panel reconnects with the recording on.
2. The **Capturing traffic** section appears under the list. Next to the panel name it shows **Recording to
   <file name>** (in red) once the capture file is open, or **Waiting for the panel to connect** until then.
3. Do one thing with the panel (turn a knob, press a button, flip a switch), type what you did in the note box, for
   example `turned the NAV1 standby knob right three clicks`, and press **Mark** (or Enter). The note is written to the
   file at that moment, so the traffic just before it belongs to the action. Wait a second between actions.
4. When you are finished, untick **Capture traffic** and press **Apply changes**. This stops the recording, so the file
   is complete.
5. Open the window again and press **Open capture folder**. The button is there whenever a panel is in the list, also
   when nothing is recording. Send the newest `cpflight-capture_` file to the developers.

## The guided checklist

Under the note box, a panel whose model has a device file shows a **Guided checklist**: one control at a time, with an
instruction such as "Press and release N1, then wait one second." Press **Done** after you did it, or **Skip (not on
my panel)** if the control does not exist on your unit. **Previous** goes back a step. Each Done or Skip writes a note
to the capture file, for example `STEP 3/29 Button C/O: done`, so the traffic just before the note belongs to that control.

**Modules.** When modules are chained to the panel (EFIS, radios, audio), the list **Panels to test** shows the panel and
every connected module, with how far each one is ("Step 4 of 21", "Finished, 1 skipped · output test done"). Click one to
work on it; its checklist and, when it has lights, its output test appear below. When its last step is done, **Next
panel** goes on with the next one that is not finished. The notes name the module: `STEP EFI1 4/21 Selector ND MODE CAPT: done`
and `STEP out ASP1 2/8 MIC VHF 2 LED: lit`. All of it is in the one capture file of the panel. The dialog names that file
at the bottom of the card. The list is there only when a module is connected; a module that is missing from it was
not found, and the note box is the way to record what it sends.

The place in each checklist is kept while MobiFlight runs, also when the dialog is closed. A new start of MobiFlight starts
at step 1 and writes a new capture file, so send every file then, and there is no need to repeat a finished panel.

The steps are built from the device file of the panel or the module, in this order:

| Step | From the device file | What the owner does |
|---|---|---|
| `Button` | a `Momentary` key | press and release it |
| `HoldButton` | a `Momentary` key with a `ReleaseCommand` | hold it for `HoldSeconds`, then let go |
| `Switch` | a `SwitchOn` and `SwitchOff` pair (one step, named by the `GroupLabel`) | flip it, wait, flip it back |
| `Selector` | the `Position` keys with one `GroupLabel` | turn it to every position, which the step names |
| `Knob` | a window with an encoder of the same command | turn it one click right, then one click left |
| `NumberKnob` | an `Absolute` encoder without a window (the bank angle) | turn it to every position |
| `StepKnob`, `StepKnobFast` | a `Relative` encoder (MINS, BARO) | `KnobClicks` slow clicks each way; then once quickly each way |
| `RangeKnob` | a `Position` encoder | turn it from end to end |
| `RangeKnobWithOff` | a `Position` encoder with `OffAbove` | the same, then press it off and on |
| `Value` | an entry of `Values`, one step per `TestValues` | set the value and send it |

`KnobClicks` and `HoldSeconds` are in the `Checklist` section of the configuration file (see [config-file.md](config-file.md)).

When a window's entry lists `BeforeTest` outputs or a `StartValue` (the V/S window does), MobiFlight sets them when the
step comes up: the V/S window and LED go on and the window shows 1800, and the step says so. You only turn the knob. **Done**,
**Skip** or **Previous** set the entry's `AfterTest` outputs (V/S LED and window off). Closing the dialog or choosing another
panel clears the window too, and coming back prepares the current step again. Nothing is sent while a config runs.

A new device file therefore gets a checklist without any code. A model that has no device file gets only the free note
box. The checklist text is translated; the notes in the capture file are always English, because the developers read them.

The note box is enabled only while the capture is writing. If the capture stops (size limit, disk error) the section
says **Recording stopped**. The dialog asks every 3 seconds which panels are capturing, so the display follows a panel that
connects late; the question is cheap and does not list the serial ports.

## What is written

The files are written to the `CpFlightCaptures` folder, next to MobiFlight's own `log.txt`, one file per start of
MobiFlight, named `cpflight-capture_<model>-<panel name>_<date>_<time>.log` (UTC). The panel name is the one chosen when the panel was added
(for example `CAPT` and `FO` for two CDUs on TCP/IP; the name does not set the side): the file holds no address, so the name is what tells two panels of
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

## Output test

The guided output test is the output side of the checklist. It needs a capturing panel, a ready connection and no
running config. Starting it switches the first LED of the device file on (`L0…`), the owner answers Lit, Not lit or
Something else, the LED is switched off and the next one comes on. Every answer is a `MARK` line
`STEP out i/N <id>: lit|not lit|other`, and every command the test sends is also noted as `Output test: <id> on|off.`
before the bytes, so a reader can match what the panel did with what was sent.

- The seven-segment windows follow the LEDs. Each window shows the values of its `TestValues` in the device file, written
  through the normal display formatter (`CpFlightDisplayTest`). The EL's files list two per window: one with 8s, so a
  dead segment shows, and one with other digits, so a stuck segment or swapped digits show (188 and 359 for the course
  and heading windows, 188 and 0.78 for the speed window, 18800 and 35900 for the altitude window, 1800 and -5800 for
  the vertical speed window). The dialog sends the display id and the value; the backend refuses any value that is not
  one of the window's `TestValues`. The question for a window is "Does it show 188?" with **Yes** and **No**; No opens
  an optional box for what the window showed. The answer is `STEP out i/N <window> <value>: yes` or `no` or
  `no - <what it showed>`.
- **Settle time and repeat.** The panel can drop a command that follows another too closely. Every command of the
  test (a window value or an output of a `BeforeTest` or `AfterTest` list) goes out at least 300 ms after the last
  command to the panel, one at a time in the order queued, and is sent a second time 300 ms later (the same command, so
  harmless). A value of the same window that has not gone out yet is dropped when a newer one comes. Commands still
  waiting when the panel is reset are dropped.
- **Windows that need outputs.** A window's `BeforeTest` list (see [json-files.md](json-files.md)) names the outputs it
  needs, in order. For the V/S window of the EL that is the V/S window output (`X1105`) and the V/S LED (`L0131`); the
  speed window needs `X1102`. They are set once, before the window's first value, and noted in the capture
  (`... shows 1800 (after setting V/S WINDOW, V/S).`). They are not kept as something the config wants, so a reset does not
  switch them on again.
- **After a window.** When another window is tested, when the test finishes or is stopped, and when a knob step ends, the
  window's `AfterTest` outputs are set (V/S LED and V/S window off, so the window is blank like the firmware default).
  A window without an `AfterTest` list is left as it is. The panel cannot be asked what a window showed, and the startup
  dump's V message is not a window value, so a window keeps its last test value: the owner presses **Reset panel** (the
  panel returns to its firmware defaults) or starts a config, which writes every value it wants. A reset does not send
  the `AfterTest` outputs, because the panel returns to its defaults by itself. The simulator, not the test, is
  responsible for the window values in normal use.
- **Window switches for free captures.** Below the output test the capture card lists every output that a window names
  in `BeforeTest` or `AfterTest`, each once, with an On and an Off button (V/S WINDOW, V/S and SPEED WINDOW on the EL). A
  press sends `CommandSetCpFlightTestOutput` with `LeaveAsIs`; the panel sends the output's command and writes
  `Window output: V/S WINDOW on.` to the capture. The output stays as it was left: the output test does not put it back,
  and a reset does not switch it on again. Like the rest of the test it is refused while a config or the test mode runs.
  The knob steps of the checklist do this by themselves; the switches are for a capture without the checklist.
- Only plain LEDs are offered: `Kind` `Led` with `VerifyAfterSend` true. The backlight and lamp test do not take a repeat,
  the battery, Mach mode, speed letter and auto-throttle outputs change how the panel behaves, and the windows are tested
  separately, see above.
- `CpFlightOutputWriter.SetTestLed` remembers what the config wanted for a LED the first time the test touches it;
  `EndTest` sends those states back (off when the config wanted nothing). Windows are not touched by `EndTest`; the panel
class sets their `AfterTest` outputs.
- The test ends when it finishes, when Stop is pressed, when the panel is reset, when another
  panel is chosen and when the dialog closes.
- A module has an output test of its own. It lives in `CpFlightController`, the base class of the panel and its modules;
  `CpFlightMcp737.FindTestTarget` finds the one a command is for by its `ModuleId`.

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
