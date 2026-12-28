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
| `Timing` (optional, top level) | file | Waiting times in milliseconds: `KnobHoldMs` (500: a window is left alone this long after a knob turn), `LedVerifyMs` (300: changed LEDs are sent again after this), `CommandSettleMs` (300, also the minimum: the gap between output test commands, because the panel drops commands that come faster), `SwitchResendMs` (5000: the switch positions are sent to the simulator again this long after it loaded an aircraft; raise it when a slow aircraft ignores them), `WriteStallMs` (2000: a serial port that takes longer to accept one command counts as lost and is opened again), `CloseWaitMs` (1000: closing the serial port waits at most this long for the last commands). A missing field gets the value shown here. |
| `Keys` | `K<id>` message the panel can send | `Id`, `Label`, `Kind` (`Momentary`, `SwitchOn`, `SwitchOff`), optional `JoystickLabel`, `Description` |
| `Outputs` | LED or function set with an `L` command | `Id`, `Component`, `Kind`, optional `JoystickLabel`, `JoystickByte`, `VerifyAfterSend`, `ClearAtStop`, `RewritesDisplay`, `StateAfterStart`, `SendFirst`, `Description` |
| `InputAxes` (optional) | value reported with a `V` message that has no window | `Index`, `Label`, `AxisId`, optional `Description` |
| `Displays` | numeric window written with a `V` command | `Index`, `Id`, `Label`, `Format` (see below), `Columns` (required with a `Joystick` block), optional `AxisId`, `Description`, `TestValues`, `StartValue`, `BeforeTest`, `AfterTest` (see below) |
| `Values` (optional) | named value exchanged at an FSUIPC style offset | `Id`, `Label`, then either `Offset`, `Size`, `Encoding` (and `Scale`), or `Parts`; optional `Description`. See below. |

## How the panel's messages map to the file

The panel and the program exchange short text messages. The first letter says which part of the device file describes one:

| Message | Direction | Part of the file | Which number is the link |
|---|---|---|---|
| `Knnn` | panel to program | `Keys` | `nnn` is the `Id`: `K021` is `"Id": 21` (N1) |
| `Laann` | program to panel | `Outputs` | `nn` is the `Component`; `aa` is the action and follows from the `Kind` and the state |
| `Xaann` | program to panel | `Outputs` with `Kind` `DisplayWindow` | the same, for blanking or showing a window |
| `Vnn` + value | both | `Displays`, or `InputAxes` for a value without a window | `nn` is the `Index`: `V03` is `"Index": 3` (heading) |
| `E0` + offset, size, value | panel to program | `Values` | the offset |

`K999` (ends the session) and `Q001` (starts it) are commands from the program, not keys. They are not in the file.

### How an `L` or `X` command is made

The command is not written in the file as a whole. The file gives the last two digits (`Component`), the config gives
the state, and the `Kind` picks the action, the two digits in the middle:

| `Kind` | State 0 | State 1 | State 2 or more |
|---|---|---|---|
| `Led` | `L11nn` off | `L01nn` on | as 1 |
| `Battery` | `L11nn` cold and dark | `L01nn` lit | as 1 |
| `MachMode` | `L11nn` IAS | `L10nn` Mach | as 1 |
| `SpeedLetter` | `L11nn` no letter | `L01nn` flashing A | `L21nn` flashing B |
| `AutoThrottleDisengage` | nothing is sent | `L00nn` disengage | as 1 |
| `DisplayWindow` | `X10nn` blank | `X11nn` shown | as 1 |

For example, the speed letter of the MCP737EL is this entry (shortened):

```json
{"Id": "SPEED LETTER", "Component": 96, "Kind": "SpeedLetter"}
```

`Component` 96 gives `L..96` and `SpeedLetter` fills in the action, so state 0 sends `L1196`, 1 sends `L0196` and 2 sends
`L2196`. The `Description` of an entry repeats the commands for the reader only: changing it does not change what is
sent.

The action numbers are the panel's own wire protocol, which is why they are in the code and not in the file: the numbers
in `CpFlightLedAction` (`CpFlightMcp737Protocol.cs`), the choice per `Kind` in `CpFlightOutputInfo.ToCommand`. The
**Outputs** table of each generated page (for example [mcp737el.md](mcp737el.md#outputs)) lists the finished commands of
every output.

### The output kinds

Output `Kind` values: `Led` (0 = off, anything else = on), `MachMode`, `SpeedLetter`, `AutoThrottleDisengage`,
`Battery` and `DisplayWindow` (an `X` command that blanks or shows the speed or V/S window). The last five are special cases that are implemented in code; a new kind of behaviour needs a code change,
a new LED does not.

`RewritesDisplay` names a display (its `Id`) whose value is written again after every change of the output. A `MachMode`
output must have it, with the id of the speed window: the panel keeps one value for IAS and one for Mach, and shows the
stored one after a change.

`StateAfterStart` is the state the panel itself has when a session starts; nothing is sent while the config wants that same
state. A `Battery` output must have it (the MCP737 starts lit, so `1`). `SendFirst` sends an output before all others; the
battery has it, so the other outputs land in the right panel state.

## How a window shows a value

`Format` of a display says how a number from a config is written to the window. Values outside the limits are sent as the
nearest limit.

| `Kind` | Shows | Fields |
|---|---|---|
| `Degrees` | a course or heading, wrapped into 000 to 359 | none |
| `SpeedOrMach` | a value between 0 and 1 as Mach (`.78`), anything else as knots (`250`) | `Min`, `Max` (knots), `MachMin`, `MachMax` |
| `Number` | a number padded with zeros, no sign (altitude `12300`) | `Min`, `Max`, `Digits`, optional `Step` |
| `SignedNumber` | the same with a sign, always (V/S `+1500`) | `Min`, `Max`, `Digits`, optional `Step` |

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

A module such as a radio panel exchanges numbers with the host at FSUIPC style offsets (a NAV1 frequency at `0350`,
for example). The `Values` section says which offsets a file's module uses. The MCP737 files have none.

- `Offset` is four hex digits, as in the vendor's documentation. `Size` is 1, 2 or 4 bytes.
- `Encoding` says how the raw number is read: `Unsigned`, `Signed`, `Bcd` (every nibble is one decimal digit, so 114.20 is
  `0x1420` and travels as the decimal `5152`), `Scaled` (needs a `Scale`, the factor) or `Bits` (a set of flags).
- A value that the module spreads over several offsets, such as an ADF frequency, lists `Parts` (at least two). Each part
  has a `Name` (its role, unique inside the value), `Offset`, `Size` and `Encoding`.

```json
"Values": [
  { "Id": "NAV1 ACTIVE", "Label": "NAV1 active frequency", "Offset": "0350", "Size": 2, "Encoding": "Bcd" },
  { "Id": "ADF1 FREQUENCY", "Label": "ADF1 frequency", "Parts": [
      { "Name": "Main", "Offset": "034C", "Size": 2, "Encoding": "Bcd" },
      { "Name": "Extension", "Offset": "0356", "Size": 2, "Encoding": "Bcd" } ] }
]
```

The program keeps the last raw value of every declared offset in memory (`CpFlightOffsetStore`). An offset that no
loaded file declares is ignored and reported once. When the panel sends an offset message (`E0`, the offset as four hex
digits, the size in bytes as one digit, then the value as a decimal number, so `E0035025152` is offset `0350`, 2 bytes,
value 5152), the program writes it to the store. Writing offsets to a panel is added in a later step.

## Rules

The JSON schema `cpflight-device.schema.json` checks every entry on its own: required fields, number ranges, allowed
kinds, no unknown fields. The C# validator then checks the rules that span entries:

- key ids, output ids, output component numbers, display indexes and display ids are each unique;
- every `SwitchOn` key has a `SwitchOff` key with the next id, and the other way round;
- an output id and a display id never clash, because both end up in the MobiFlight joystick definition;
- axis ids are unique across displays and input axes, and an input axis never has the index of a display;
- `RewritesDisplay` of an output names a display of the file, and every `MachMode` output has one;
- every `Battery` output has a `StateAfterStart`;
- in the `Format` of a display, `Min` is below `Max`, `MachMin` below `MachMax`, the limits fit `Digits`, and a `Number` has no
  `Min` below 0;
- a `SwitchOff` key has no `JoystickLabel`;
- with a `Joystick` block: the `InstanceName` is `CPFlight ` and the model name, every display has `Columns`, and no two
  outputs or displays have the same joystick byte (`JoystickByte` or `Component` of an output, `Index` of a display);
- value ids are unique, and the part names inside a multi-part value are unique and present;
- a `Scaled` value has a `Scale`, and no other encoding has one;
- no two values (or parts) overlap: a 4 byte value at `0350` also covers `0351` to `0353`;
- a value is either one offset (`Offset`, `Size`, `Encoding`) or `Parts`, never both.

Two different files may declare the same offset only with the same size and encoding. If they disagree, the program
reports it once and blocks the offset for both files.

A file that fails is skipped and every reason is written to the log. Other files still load. If two files describe the
same `Model`, the first one found wins and the second is reported.

## Adding or changing an entry

1. Edit the `device.<name>.json` file. Take ids and component numbers from the vendor's serial documentation.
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
