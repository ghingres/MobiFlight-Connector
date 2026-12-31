# Describing a CPFlight panel in a device file

The keys, LED outputs and displays of a CPFlight panel are not written in C#. They are read at start-up from a
`device.<name>.json` file in the `Joysticks` folder, the same way MobiFlight reads its own `*.joystick.json` files.
The shipped files are `device.mcp737el.json`, `device.mcp737ng.json` and `device.mcp737pro.json`; the generated
references are [mcp737el.md](mcp737el.md), [mcp737ng.md](mcp737ng.md) and [mcp737pro.md](mcp737pro.md).
[mcp737-models.md](mcp737-models.md) compares the three.

## What the file holds

| Part | One entry per | Fields |
|---|---|---|
| `Connections` (optional, top level) | way the model can be connected | `Serial` (USB or RS232 COM port) and/or `Tcp` (Ethernet). Missing means `Serial` only. The dialog and the backend refuse any other combination. |
| `Joystick` (optional, top level) | file | `InstanceName`, `VendorId`, `ProductId`, optional `Mode`. The head of the MobiFlight joystick definition; see [json-files.md](json-files.md#what-the-joystick-definition-needs). |
| `Timing` (optional, top level) | file | Waiting times in milliseconds: `KnobHoldMs` (500: a window is left alone this long after a knob turn), `LedVerifyMs` (300: changed LEDs are sent again after this), `CommandSettleMs` (300, also the minimum: the gap between output test commands, because the panel drops commands that come faster), `SwitchResendMs` (5000: the switch positions are sent to the simulator again this long after it loaded an aircraft; raise it when a slow aircraft ignores them), `WriteStallMs` (2000: a serial port that takes longer to accept one command counts as lost and is opened again), `CloseWaitMs` (1000: closing the serial port waits at most this long for the last commands), `ValueJoinMs` (500: a value that comes in two messages waits this long for the second one). A missing field gets the value shown here. |
| `Keys` | button, or position of a switch or selector | `Command`, `Label`, `Kind` (`Momentary`, `SwitchOn`, `SwitchOff`, `Position`), `Button` (not on `SwitchOff`), `GroupLabel` (not on `Momentary`), `ReleaseCommand` (`Momentary` only, optional), optional `Description` |
| `Outputs` | LED or function the program can set | `Id`, `States`, optional `Label`, `VerifyAfterSend`, `ClearAtStop`, `RewritesDisplay`, `StateAfterStart`, `SendFirst`, `PanelPower`, `Description` |
| `Encoders` (optional) | knob or selector that reports a number | `Command`, `Label`, `AxisId`, optional `Kind` (`Absolute` or `Relative`), `DecreaseButton` and `IncreaseButton` (`Relative` only), `Description` |
| `Displays` | numeric window | `Command`, `Id`, `Label`, `Format` (see below), optional `Description`, `TestValues`, `StartValue`, `BeforeTest`, `AfterTest` (see below) |
| `Values` (optional) | finished value the panel sends in one go | `Id`, `Label`, `Commands`, `Kind`, `AxisId`, optional `Writable` with `Min` and `Max`, `Description`. See below. |

## How the panel's messages map to the file

The panel and the program exchange short text messages. The device file holds them as they are in CPFlight's command
lists, in a field that is called `Command` for a key, an encoder and a display, and in the `States` of an output:

| Message | Direction | Part of the file | Example |
|---|---|---|---|
| `K021` | panel to program | `Keys`: `Command` is the whole message | N1 pressed |
| `L0121`, `X1102` | program to panel | `Outputs`: one whole command for each state in `States` | N1 LED on, speed window shown |
| `V03` + value | panel to program | `Encoders`: `Command` is the part before the value | heading knob turned to 090: `V03 090` |
| `V10` + direction + step | panel to program | `Encoders` of the `Kind` `Relative` | MINS knob 10 up: `V101010` |
| `V03` + value | program to panel | `Displays`: `Command` is the part before the value | show 090 in the heading window |
| `E0FRQ01A` + text | program to panel | `Displays` of a chained module, with a `Format` of the `Kind` `Text` | `E0FRQ01AILS 109.50` |
| `E003502` + number | both ways | `Values`: `Commands` is the part before the number | NAV1 set to 114.20: `E0035025152` |

A command is given by the panel; it cannot be chosen. `K999` (ends the session) and `Q001` (starts it) are commands from the
program, not keys. They are not in the file. A key does not have to start with `K`: any fixed text the panel sends for a
button can be a `Command`.

### Keys

```json
{ "Command": "K021", "Button": 21, "Label": "N1", "Kind": "Momentary" },
{ "Command": "K037", "Button": 37, "Label": "FD CAPT ON", "Kind": "SwitchOn", "GroupLabel": "FD CAPT" },
{ "Command": "K038", "Label": "FD CAPT OFF", "Kind": "SwitchOff", "GroupLabel": "FD CAPT" }
```

- `Button` is the number of the button in MobiFlight. The MCP737 files use the digits of the command, but any free number will
  do. Saved configs refer to a button by this number, so do not change it on a panel in use.
- A two-position switch is **one** button in MobiFlight: on is a press, off is the release. Its two keys have the same
  `GroupLabel`, which is the name MobiFlight shows. Only the `SwitchOn` key has a `Button`.
- A button that sends one text when it is pressed and another when it is let go has a `ReleaseCommand` (`Z00020` and `Z00021`
  for the TEST button of a NAV radio). It is held in MobiFlight for as long as the user holds it.
- A selector with several positions has one key of the kind `Position` for each, and **every position is a button of its
  own**: it is pressed when the selector enters it and released when the selector leaves it. The positions have the same
  `GroupLabel`, and MobiFlight shows it with the label of the position (`ND MODE MAP`).

### Outputs

`States` lists the complete command for every state a config can set. The number is what the config sends to the output:

```json
{ "Id": "N1", "States": { "0": "L1121", "1": "L0121" } },
{ "Id": "SPEED LETTER", "States": { "0": "L1196", "1": "L0196", "2": "L2196" } },
{ "Id": "A/T DISENGAGE", "States": { "1": "L0097" } }
```

(The last two are shortened.) 0 is off, blank or normal, 1 is on or shown, and higher numbers mean what the panel makes of
them. A number above the highest state counts as the highest, a negative one as 0. A state that is not listed sends
nothing: `A/T DISENGAGE` has no command for 0. A new sort of output with fixed commands therefore needs no C# code. The
`Description` is for the reader only: changing it does not change what is sent.

| Field | Default | Meaning |
|---|---|---|
| `Label` | the `Id` | The name in MobiFlight. Saved configs refer to an output by it, so do not change it on a panel in use. |
| `VerifyAfterSend` | `true` | Send the command a second time shortly after, in case the panel missed it. `false` for a command that must not be repeated (lamp test, backlight) and for an output that changes how the panel behaves. The guided output test only offers outputs that have it on. |
| `ClearAtStop` | `true` | Send state 0 when the config stops. `false` for an output that keeps its state. |
| `RewritesDisplay` | none | The `Id` of a display whose value is written again after every change of the output. `IAS/MACH MODE` needs it for the speed window: the panel keeps one value for IAS and one for Mach, and shows the stored one after a change. |
| `StateAfterStart` | none | The state the panel itself has when a session starts. Nothing is sent while the config wants that same state. |
| `SendFirst` | `false` | Send this output before all others, so they land in the right panel state. |
| `PanelPower` | `false` | The output is the power of the panel: after its command for state 1 the panel reports every switch position again, and the program waits for them. Only the battery has it. It needs `StateAfterStart` (the MCP737 starts lit, so `1`) and commands for 0 and 1. |

### Encoders and displays

An encoder is a knob or selector that reports a number, a display is a window the program can write. They belong together
when they have the same `Command`: turning the `V03` knob drives the `V03` window. The bank angle selector (`V09`) has no
window, so it is only in `Encoders`. The value is absolute (the heading), not a number of clicks.

`AxisId` is the axis in MobiFlight, 48 to 55, each used once. Saved configs refer to an axis by a name made from it, so do not
change it on a panel in use.

#### Relative encoders

The MINS and BARO knobs of an EFIS have no window, and the panel does not know the value. They report a step: a direction
(0 is down, 1 is up) and three digits, so `V101010` is 10 up and `V100002` is 2 down.

```json
{ "Command": "V10", "Label": "MINS", "Kind": "Relative", "AxisId": 48, "DecreaseButton": 36, "IncreaseButton": 37 }
```

Such a knob gives a config two ways to use it. Use one of them, not both:

- **The axis gives the step with its sign.** In an input action `$` is the current value and `@` is the step, so `$+@`
  adds it. This works for FSUIPC offsets, MobiFlight variables, X-Plane datarefs and ProSim. MSFS custom code has no `$`.
- **The two buttons** are pressed once for every message, whatever the step is. They are for simulators that only take
  "one up" and "one down", such as the PMDG aircraft (`35507 (>K:ROTOR_BRAKE)` is one notch up of the captain's MINS). A fast
  turn moves the value more slowly there than the step says.

"Scan for input" finds the button; pick the axis from the list. A step is never repeated when a config starts. The button
numbers must differ from those of the keys, and a relative encoder cannot have the `Command` of a display.

#### Position knobs

The tilt and gain knobs of the weather radar have a fixed range. The panel sends where they stand: `WXR_AN010530` is 530.

```json
{ "Command": "WXR_AN01", "Label": "TILT L", "Kind": "Position", "AxisId": 48 }
```

- The axis gives the number as the panel sends it, 0 to 1023, like an analog input of a MobiFlight board. A config turns it into
  what the simulator wants, for example with `@/1023*100`.
- At the start the panel can report a knob twice, the first time with a wrong number. Only the last one counts.
- The position is sent to the simulator again when a config starts and when an aircraft is loaded, as for a switch.
- A volume knob of the audio panel can be pressed off; it then sends a number outside its range (about 1016 instead of 0 to 673).
  `"OffAbove": 700, "OnButton": 19` makes that a button: pressed while the knob is on, released when it is off. The axis never
  gets the 1016. The two fields belong together.
- The `Command` of a Position knob does not start with `V`; the other two kinds always have a `V` command.

## A CDU with a screen

`device.cdu737pro.json` describes the Ethernet CDU. Every text that goes over the wire is in the file. A file has these sections
together or not at all:

| Field | What it holds |
|---|---|
| `KeysFrom` | The device file the keys are taken from, here `device.cdu.json`: both CDUs send the same keys. It replaces `Keys`. |
| `Sides` | The places the CDU can be used in, the default first. `PageFeed` is the address the pages arrive on, and `Placeholders` fills the marks of the file and of the keys (`{Unit}` is the last digit of a key). |
| `Messages` | `Start` and `End` go around every message. `OnConnect` lists what is sent once after connecting. `IgnoreReceived` lists the characters to skip between keys. |
| `Screen.Areas` | The parts of the screen that are sent as a whole, with their rows and the `Command` in front. Together they cover rows 1 to 14 once. |
| `Screen.RowStart`, `RowEnd` | What is sent before and after each row. The row starts in the size and colour that `RowStart` sets. |
| `Screen.Sizes`, `Colours` | `MobiFlight` is the value in a MobiFlight page, `Send` the code for the CDU. `UnknownColour` is sent for a colour that is not listed. |
| `Screen.Characters` | Characters the CDU has under another byte. Write a byte as an escape: `\u00B0` is byte B0. A character is one byte, so a character above FF needs an entry; without one `UnknownCharacter` is shown. |
| `Lamps` | The `Command` with the mark `[Lamps]`, the characters for `On` and `Off`, and the lamp at each position. The `Id` is the name of the output in MobiFlight. |

Every section and entry can have a `$comment`. In this file a note that starts with **GUESS** or **NOT KNOWN** marks what was not read
from a recording (the lamps say it in their `Description`, which is also on the reference page). Search the file for these two
words to see what still has to be confirmed, and remove the note when it is.

**When the code of a colour is found**, for example amber, change `Send` of that colour (and its `Name`), generate `cdu737pro.md` again, and
it works. The colours without a known code are sent as white.

A page must not contain the start, end or code characters (`!`, `^`, `@`), or the CDU would read them as a command. MobiFlight shows
`UnknownCharacter` instead.

## How a window shows a value

`Format` of a display says how a number from a config is written to the window. Values outside the limits are sent as the
nearest limit.

| `Kind` | Shows | Fields |
|---|---|---|
| `Degrees` | a course or heading, wrapped into 000 to 359 | none |
| `SpeedOrMach` | a value between 0 and 1 as Mach (`.78`), anything else as knots (`250`) | `Min`, `Max` (knots), `MachMin`, `MachMax` |
| `Number` | a number padded with zeros, no sign (altitude `12300`) | `Min`, `Max`, `Digits`, optional `Step` |
| `SignedNumber` | the same with a sign, always (V/S `+1500`) | `Min`, `Max`, `Digits`, optional `Step` |
| `Text` | a text as the config gives it, for example the mode and frequency of a multi-mode NAV radio (`ILS 109.50`) | `Pattern`, `Length` |

`Pattern` is a regular expression that the whole text must fit. A text that does not fit is not sent, and the log says so once.

`Step` cuts the value down to a multiple: 100 for the altitude, because the panel keeps hundreds only. A new kind needs a
code change; other limits do not.

## What a window needs for the test

The output test and the checklist read what to show and what to switch from the device file, so a new model needs no
code for them. For each display, optionally:

- `TestValues`: what the output test shows in the window (for example `["188", "359"]`: eights show a dead segment,
  other digits show a stuck one). Without it the window is not tested.
- `StartValue`: what the checklist writes when the window's knob step starts.
- `BeforeTest` and `AfterTest`: outputs of the same file to set before and after, in order. The V/S window of the EL
  needs `V/S WINDOW` on to show anything, and the file also lights the V/S LED, so the owner sees the window is active.

Every value goes through the display formatter, so a value the window cannot show is reported when the file loads. The
full field table is in [json-files.md](json-files.md).

## Values

A radio does not report every click of its knob. The user dials a frequency on the panel and presses a button, and the panel
sends the finished frequency in one message. The `Values` section describes such a message:

```json
"Values": [
  { "Id": "FREQUENCY", "Label": "NAV1 FREQUENCY", "Commands": ["E003502"], "Kind": "NavFrequency", "AxisId": 48,
    "Writable": true, "Min": 108, "Max": 117.97 }
]
```

- `Commands` is the start of the message, as in CPFlight's lists: `E0`, the offset (`0350`) and the size in bytes (`2`). The
  number follows it: `E0035025152`.
- `Kind` says how the number is read. `NavFrequency`: 5152 is `0x1420`, which means 114.20 MHz. `ComFrequency`: the same, but
  the panel leaves out the third decimal, and the program puts it back: 08994 is `0x2322`, which means 123.225 MHz. That
  works for the 25 kHz channels; the message has no room for every 8.33 kHz channel. `AdfFrequency`: kHz in two messages, so it
  has two `Commands`: first the one with the thousands and the tenths, then the one with the digits between them. 1232.7 is
  `E003562263` (`0x0107`) and `E0034C20562` (`0x0232`). `TransponderCode`: 04608 is `0x1200`, which means
  1200; a digit above 7 is refused. `PlainNumber`: the digits after a text command as they are
  (`HF1A1234` gives 1234), because CPFlight does not say what they mean; the panel only sends it. A new kind needs code (`CpFlightValueFormatter`).
- `AxisId` is the axis in MobiFlight. Each press gives one event, and `@` in the input action is the frequency in MHz (`114.2`),
  for example `@ 1000000 * (>K:NAV1_RADIO_SET_HZ)` in MSFS. The same frequency sent twice gives two events.
- `Writable` means the panel accepts the value as well. It then appears as a display with the `Id` of the value, and a config writes
  the simulator's frequency in MHz to it. A number outside `Min` and `Max` is not sent. A frequency the user just set
  stays on the panel until the config wants a different one.
- `TestValues`, optional, are the values the guided checklist asks the owner to set, for example `["110.30", "113.65"]`: one
  step each. Every value must fit the `Kind`, and `Min` and `Max` of a `Writable` value. Without them there is one step
  that asks for any value.
- With two `Commands`, one event is raised when both messages are there. If the second one does not come within `ValueJoinMs`,
  the program takes the missing part from the frequency the panel stood on before. When that is not known, right after the
  start, it raises nothing and says so in the log. Writing takes about a second, because the commands go out one at a time,
  each twice: the panel can drop a command that follows another too closely.

The program also keeps the last raw number of every declared offset in memory (`CpFlightOffsetStore`). An offset that no loaded
file declares is ignored and reported once.

## Rules

The JSON schema `cpflight-device.schema.json` checks every entry on its own: required fields, number ranges, allowed
kinds, no unknown fields. The C# validator then checks the rules that span entries:

- key commands, button numbers, output ids, display ids, display commands, encoder commands and axis ids are each unique, and
  no two outputs share a command;
- a `Momentary` or `SwitchOn` key has a `Button`, a `SwitchOff` key has none;
- a `SwitchOn` or `SwitchOff` key has a `GroupLabel`, a `Momentary` key has none, and every `GroupLabel` has exactly one key of
  each of the two kinds;
- an output id and a display id never clash, because both end up in the MobiFlight joystick definition;
- `RewritesDisplay` of an output names a display of the file;
- at most one output has `PanelPower`, and it has a `StateAfterStart` and commands for the states 0 and 1;
- an output that `BeforeTest` or `AfterTest` names exists and has that state;
- in the `Format` of a display, `Min` is below `Max`, `MachMin` below `MachMax`, the limits fit `Digits`, and a `Number` has no
  `Min` below 0;
- with a `Joystick` block: the `InstanceName` is `CPFlight ` and the model name, and there are at most 255 outputs and displays
  together;
- value ids are unique, and the part names inside a multi-part value are unique and present;
- a `Scaled` value has a `Scale`, and no other encoding has one;
- no two values (or parts) overlap: a 4 byte value at `0350` also covers `0351` to `0353`;
- a value is either one offset (`Offset`, `Size`, `Encoding`) or `Parts`, never both.

Two different files may declare the same offset only with the same size and encoding. If they disagree, the program
reports it once and blocks the offset for both files.

A file that fails is skipped and every reason is written to the log. Other files still load. If two files describe the
same `Model`, the first one found wins and the second is reported.

## Adding or changing an entry

1. Edit the `device.<name>.json` file. Take the commands from the vendor's serial documentation. For a chained module,
   start from the file of a similar one; [config-file.md](config-file.md#modules-with-a-device-file) lists them.
2. Give the file a `Joystick` block, so MobiFlight offers the buttons, axes and outputs. The joystick definition is
   generated from the device file; there is no `*.joystick.json` file to write. See
   [json-files.md](json-files.md#the-mobiflight-joystick-definition).
3. Replace `docs/cpflight/<model>.md` with the text `CpFlightDeviceDocumentation.ToMarkdown` produces. A unit test fails
   when the page is out of date and says so.
4. List the model in `cpflight.config.json`, with its `Device` entry (see `config-file.md`). [json-files.md](json-files.md) shows which
   file to change for which kind of edit.
5. Run the CPFlight unit tests.

A new model also needs its name in the `DataRow` lists of the tests that check the shipped files
(`DeviceDescriptionTests`, `CpFlightMcp737Tests`).
