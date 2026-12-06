# Describing a CPFlight panel in a device file

The keys, LED outputs and displays of a CPFlight panel are not written in C#. They are read at start-up from a
`*.cpflight.json` file in the `Joysticks` folder, the same way MobiFlight reads its own `*.joystick.json` files.
The shipped example is `Joysticks/cpflight/mcp737el.cpflight.json`; the generated reference for it is
[mcp737el.md](mcp737el.md).

## What the file holds

| Part | One entry per | Fields |
|---|---|---|
| `Keys` | `K<id>` message the panel can send | `Id`, `Label`, `Kind` (`Momentary`, `SwitchOn`, `SwitchOff`), optional `Description` |
| `Outputs` | LED or function set with an `L` command | `Id`, `Component`, `Kind`, optional `VerifyAfterSend`, `ClearAtStop`, `Description` |
| `Displays` | numeric window written with a `V` command | `Index`, `Id`, `Label`, optional `Description` |

Output `Kind` values: `Led` (0 = off, anything else = on), `MachMode`, `SpeedLetter`, `AutoThrottleDisengage`,
`Battery` and `DisplayWindow` (an `X` command that blanks or shows the speed or V/S window). The last five are special cases that are implemented in code; a new kind of behaviour needs a code change,
a new LED does not.

## Rules

The JSON schema `cpflight-device.schema.json` checks every entry on its own: required fields, number ranges, allowed
kinds, no unknown fields. The C# validator then checks the rules that span entries:

- key ids, output ids, output component numbers, display indexes and display ids are each unique;
- every `SwitchOn` key has a `SwitchOff` key with the next id, and the other way round;
- an output id and a display id never clash, because both end up in the MobiFlight joystick definition.

A file that fails is skipped and every reason is written to the log. Other files still load. If two files describe the
same `Model`, the first one found wins and the second is reported.

## Adding or changing an entry

1. Edit the `*.cpflight.json` file. Take ids and component numbers from the vendor's serial documentation.
2. Edit `cpflight_mcp737el.joystick.json` so MobiFlight shows the same buttons, axes and outputs. A unit test compares the two
   files and fails when they disagree.
3. Replace `docs/cpflight/mcp737el.md` with the text `CpFlightDeviceDocumentation.ToMarkdown` produces. A unit test fails
   when the page is out of date and says so.
4. Run the CPFlight unit tests.
