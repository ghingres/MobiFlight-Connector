# CPFlight 737 cargo fire panel

Model name reported by the panel: `CARGO737`.
Generated from `device.cargo.json (module CARGO)`. Do not edit this page; edit the JSON file and generate it again.

## Keys

Commands the panel sends. A momentary key is reported when it is released. A two-position switch has one command for each position; both belong to the same switch, which is one button in MobiFlight: on is a press, off is the release. Every position of a selector is a button of its own, which stays pressed while the selector stands on it.

| Command | Button | Label | Kind | Switch | Notes |
|---|---|---|---|---|---|
| CARGOKEY1 | 1 | FWD ARM | Momentary |  |  |
| CARGOKEY2 | 2 | DISCH | Momentary |  |  |
| CARGOKEY3 | 3 | AFT ARM | Momentary |  |  |
| CARGOKEY4 | 4 | TEST | Momentary |  |  |
| CARGOCOM2_0 | 5 | A | Position | DET SELECT FWD |  |
| CARGOCOM2_1 | 6 | NORM | Position | DET SELECT FWD |  |
| CARGOCOM2_2 | 7 | B | Position | DET SELECT FWD |  |
| CARGOCOM1_0 | 8 | A | Position | DET SELECT AFT |  |
| CARGOCOM1_1 | 9 | NORM | Position | DET SELECT AFT |  |
| CARGOCOM1_2 | 10 | B | Position | DET SELECT AFT |  |

## Outputs

LEDs and functions the host sets, with the command for each state. "Repeat" means the command is sent a second time shortly after, to cover a command the panel missed. "Clear at stop" means the output is turned off when the config stops.

| Id | State to command | Repeat | Clear at stop | Notes |
|---|---|---|---|---|
| DETECTOR FAULT LED | 0 = E0CARGOLED01OFF, 1 = E0CARGOLED01ON | yes | yes |  |
| AFT LED | 0 = E0CARGOLED02OFF, 1 = E0CARGOLED02ON | yes | yes |  |
| FWD LED | 0 = E0CARGOLED03OFF, 1 = E0CARGOLED03ON | yes | yes |  |
| AFT ARMED LED | 0 = E0CARGOLED04OFF, 1 = E0CARGOLED04ON | yes | yes |  |
| FWD ARMED LED | 0 = E0CARGOLED05OFF, 1 = E0CARGOLED05ON | yes | yes |  |
| EXT AFT LED | 0 = E0CARGOLED06OFF, 1 = E0CARGOLED06ON | yes | yes |  |
| EXT FWD LED | 0 = E0CARGOLED07OFF, 1 = E0CARGOLED07ON | yes | yes |  |
| DISCH LED | 0 = E0CARGOLED08OFF, 1 = E0CARGOLED08ON | yes | yes |  |
