# CPFlight 737 trim panel

Model name reported by the panel: `TRIM737`.
Generated from `device.trim.json (module TRIM)`. Do not edit this page; edit the JSON file and generate it again.

## Outputs

LEDs and functions the host sets, with the command for each state. "Repeat" means the command is sent a second time shortly after, to cover a command the panel missed. "Clear at stop" means the output is turned off when the config stops.

| Id | State to command | Repeat | Clear at stop | Notes |
|---|---|---|---|---|
| OFF LABEL | 0 = E02EBY, 1 = E02EBX | yes | yes | 1 shows the text OFF on the trim display. |

## Displays

Numeric windows. The host writes one by sending the command followed by the value.

| Command | Id | Label | Notes |
|---|---|---|---|
| E02EC04 | LCD TRIM | TRIM | In percent of the full range, with a sign. |
| E02EB04 | LCD AILERON TRIM | AILERON TRIM | In percent of the full range, with a sign. |
