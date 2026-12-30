# CPFlight 737 radar panel (older version)

Model name reported by the panel: `RADAR737`.
Generated from `device.radar.json (module RADAR)`. Do not edit this page; edit the JSON file and generate it again.

## Keys

Commands the panel sends. A momentary key is reported when it is released. A two-position switch has one command for each position; both belong to the same switch, which is one button in MobiFlight: on is a press, off is the release. Every position of a selector is a button of its own, which stays pressed while the selector stands on it.

| Command | Button | Label | Kind | Switch | Notes |
|---|---|---|---|---|---|
| RADARKEY3 | 1 | KEY | Momentary |  |  |
| RADARCOM1_0 | 2 | WX | Position | MODE |  |
| RADARCOM1_1 | 3 | WX+T | Position | MODE |  |
| RADARCOM1_2 | 4 | WXR (VAR) | Position | MODE |  |
| RADARCOM1_3 | 5 | MAP | Position | MODE |  |
| RADARCOM1_4 | 6 | TEST | Position | MODE |  |

## Outputs

LEDs and functions the host sets, with the command for each state. "Repeat" means the command is sent a second time shortly after, to cover a command the panel missed. "Clear at stop" means the output is turned off when the config stops.

| Id | State to command | Repeat | Clear at stop | Notes |
|---|---|---|---|---|
| KEY LED | 0 = E0RADARLED01OFF, 1 = E0RADARLED01ON | yes | yes |  |
| CAL LED | 0 = E0RADARLED02OFF, 1 = E0RADARLED02ON | yes | yes |  |

## Knob positions

Knobs with a fixed range: the panel sends the command followed by where the knob stands, also at the start. The position is sent to the simulator again when a config starts and when an aircraft is loaded. A number above "Off above" means that the knob is switched off: its button is released and the axis keeps its last value.

| Command | Label | Axis | Off above | On button | Notes |
|---|---|---|---|---|---|
| RADARAN0 | TILT | 48 |  |  | 0 to 1023. |
| RADARAN1 | GAIN | 49 |  |  | 0 to 1023. |
