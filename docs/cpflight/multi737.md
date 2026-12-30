# CPFlight 737 multi radio panel MULTI1

Model name reported by the panel: `MULTI737`.
Generated from `device.multi.json (module M_VHF1)`. Do not edit this page; edit the JSON file and generate it again.

## Keys

Commands the panel sends. A momentary key is reported when it is released. A two-position switch has one command for each position; both belong to the same switch, which is one button in MobiFlight: on is a press, off is the release.

| Command | Button | Label | Kind | Switch | Notes |
|---|---|---|---|---|---|
| MULTI1KEY01 | 1 | VHF 1 | Momentary |  |  |
| MULTI1KEY02 | 2 | VHF 2 | Momentary |  |  |
| MULTI1KEY03 | 3 | VHF 3 | Momentary |  |  |
| MULTI1KEY04 | 4 | HF 1 | Momentary |  |  |
| MULTI1KEY05 | 5 | AM | Momentary |  |  |
| MULTI1KEY06 | 6 | HF 2 | Momentary |  |  |
| MULTI1KEY07 | 7 | PNL OFF | Momentary |  |  |
| MULTI1KEY08, release MULTI1KEY18 | 8 | TEST | Momentary |  |  |

## Outputs

LEDs and functions the host sets, with the command for each state. "Repeat" means the command is sent a second time shortly after, to cover a command the panel missed. "Clear at stop" means the output is turned off when the config stops.

| Id | State to command | Repeat | Clear at stop | Notes |
|---|---|---|---|---|
| TOP LED | 0 = E0MULTI1LED07OFF, 1 = E0MULTI1LED07ON | yes | yes |  |
| TUNING STEP | 0 = E0FREQ25, 1 = E0FREQ83 | yes | no | 0 tunes in steps of 0.025 MHz, 1 in steps of 0.005 MHz. |

## Values

Finished values the panel sends in one go: the command followed by the number. The axis gives the value. A value with limits can also be written by a config, as a display with the id of the value.

| Id | Label | Command | Kind | Axis | Written | Notes |
|---|---|---|---|---|---|---|
| VHF 1 ACTIVE | VHF 1 ACTIVE | E0034E2 | ComFrequency | 48 | 118.00 to 136.99 |  |
| VHF 1 STANDBY | VHF 1 STANDBY | E0311A2 | ComFrequency | 49 | no |  |
| VHF 2 ACTIVE | VHF 2 ACTIVE | E031182 | ComFrequency | 50 | 118.00 to 136.99 |  |
| VHF 2 STANDBY | VHF 2 STANDBY | E0311C2 | ComFrequency | 51 | no |  |
| VHF 3 ACTIVE | VHF 3 ACTIVE | E0VHF3 | PlainNumber | 52 | no | Six digits as the panel sends them; CPFlight does not say how to read them. |
