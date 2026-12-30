# CPFlight 737 multi-mode NAV radio panel NAV1

Model name reported by the panel: `MMNAV737`.
Generated from `device.mmnav.json (module M_NAV1)`. Do not edit this page; edit the JSON file and generate it again.

## Keys

Commands the panel sends. A momentary key is reported when it is released. A two-position switch has one command for each position; both belong to the same switch, which is one button in MobiFlight: on is a press, off is the release.

| Command | Button | Label | Kind | Switch | Notes |
|---|---|---|---|---|---|
| NAVKEY01_1 | 1 | 1 | Momentary |  |  |
| NAVKEY02_1 | 2 | 2 | Momentary |  |  |
| NAVKEY03_1 | 3 | 3 | Momentary |  |  |
| NAVKEY04_1 | 4 | 4 | Momentary |  |  |
| NAVKEY05_1 | 5 | 5 | Momentary |  |  |
| NAVKEY06_1 | 6 | 6 | Momentary |  |  |
| NAVKEY07_1 | 7 | 7 | Momentary |  |  |
| NAVKEY08_1 | 8 | 8 | Momentary |  |  |
| NAVKEY09_1 | 9 | 9 | Momentary |  |  |
| NAVKEY10_1 | 10 | CLR | Momentary |  |  |
| NAVKEY15_1 | 11 | CLR LONG | Momentary |  |  |
| NAVKEY11_1 | 12 | MODE UP | Momentary |  |  |
| NAVKEY12_1 | 13 | MODE DOWN | Momentary |  |  |
| NAVKEY13_1 | 14 | TEST | Momentary |  |  |
| NAVKEY14_1 | 15 | ACT-STBY | Momentary |  |  |

## Displays

Text windows. The host writes one by sending the command followed by the value.

| Command | Id | Label | Notes |
|---|---|---|---|
| E0FRQ01A | LCD ACTIVE | ACTIVE | The mode and the frequency, for example ILS 109.50 or GLS 12354. An underscore is an empty place: VOR ___.__ |
| E0FRQ01S | LCD STANDBY | STANDBY | The mode and the frequency, for example ILS 109.50 or GLS 12354. An underscore is an empty place: VOR ___.__ |
