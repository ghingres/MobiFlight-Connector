# CPFlight 737 fire panel

Model name reported by the panel: `FIRE737`.
Generated from `device.fire.json (module FIRE)`. Do not edit this page; edit the JSON file and generate it again.

## Keys

Commands the panel sends. A momentary key is reported when it is released. A two-position switch has one command for each position; both belong to the same switch, which is one button in MobiFlight: on is a press, off is the release. Every position of a selector is a button of its own, which stays pressed while the selector stands on it.

| Command | Button | Label | Kind | Switch | Notes |
|---|---|---|---|---|---|
| FIREKEY0 | 1 | BELL CUTOUT | Momentary |  |  |
| FIREINT4_2 | 2 | A | Position | OVHT DET 1 |  |
| FIREINT4_0 | 3 | NORMAL | Position | OVHT DET 1 |  |
| FIREINT4_1 | 4 | B | Position | OVHT DET 1 |  |
| FIREINT3_2 | 5 | A | Position | OVHT DET 2 |  |
| FIREINT3_0 | 6 | NORMAL | Position | OVHT DET 2 |  |
| FIREINT3_1 | 7 | B | Position | OVHT DET 2 |  |
| FIREINT2_2 | 8 | FAULT/INOP | Position | DETECTOR TEST |  |
| FIREINT2_0 | 9 | CENTER | Position | DETECTOR TEST |  |
| FIREINT2_1 | 10 | OVHT/FIRE | Position | DETECTOR TEST |  |
| FIREINT1_2 | 11 | 1 | Position | EXT TEST |  |
| FIREINT1_0 | 12 | CENTER | Position | EXT TEST |  |
| FIREINT1_1 | 13 | 2 | Position | EXT TEST |  |
| FIREINT6_0 | 14 | DOWN | Position | DISCH 1 |  |
| FIREINT6_3 | 15 | UP | Position | DISCH 1 |  |
| FIREINT6_1 | 16 | LEFT | Position | DISCH 1 |  |
| FIREINT6_2 | 17 | RIGHT | Position | DISCH 1 |  |
| FIREINT5_0 | 18 | DOWN | Position | DISCH APU |  |
| FIREINT5_3 | 19 | UP | Position | DISCH APU |  |
| FIREINT5_1 | 20 | LEFT | Position | DISCH APU |  |
| FIREINT5_2 | 21 | RIGHT | Position | DISCH APU |  |
| FIREINT7_0 | 22 | DOWN | Position | DISCH 2 |  |
| FIREINT7_3 | 23 | UP | Position | DISCH 2 |  |
| FIREINT7_1 | 24 | LEFT | Position | DISCH 2 |  |
| FIREINT7_2 | 25 | RIGHT | Position | DISCH 2 |  |

## Outputs

LEDs and functions the host sets, with the command for each state. "Repeat" means the command is sent a second time shortly after, to cover a command the panel missed. "Clear at stop" means the output is turned off when the config stops.

| Id | State to command | Repeat | Clear at stop | Notes |
|---|---|---|---|---|
| R BOTTLE DISCHARGED LED | 0 = E0FIRELED01OFF, 1 = E0FIRELED01ON | yes | yes |  |
| L BOTTLE DISCHARGED LED | 0 = E0FIRELED02OFF, 1 = E0FIRELED02ON | yes | yes |  |
| ENG 2 OVERHEAT LED | 0 = E0FIRELED03OFF, 1 = E0FIRELED03ON | yes | yes |  |
| WHEEL WELL LED | 0 = E0FIRELED04OFF, 1 = E0FIRELED04ON | yes | yes |  |
| ENG 1 OVERHEAT LED | 0 = E0FIRELED05OFF, 1 = E0FIRELED05ON | yes | yes |  |
| FAULT LED | 0 = E0FIRELED06OFF, 1 = E0FIRELED06ON | yes | yes |  |
| APU DET INOP LED | 0 = E0FIRELED07OFF, 1 = E0FIRELED07ON | yes | yes |  |
| APU BOTTLE DISCHARGED LED | 0 = E0FIRELED08OFF, 1 = E0FIRELED08ON | yes | yes |  |
| TEST APU LED | 0 = E0FIRELED09OFF, 1 = E0FIRELED09ON | yes | yes |  |
| TEST L LED | 0 = E0FIRELED10OFF, 1 = E0FIRELED10ON | yes | yes |  |
| TEST R LED | 0 = E0FIRELED11OFF, 1 = E0FIRELED11ON | yes | yes |  |
| LEVER 1 LED | 0 = E0FIRELED12OFF, 1 = E0FIRELED12ON | yes | yes |  |
| LEVER APU LED | 0 = E0FIRELED13OFF, 1 = E0FIRELED13ON | yes | yes |  |
| LEVER 2 LED | 0 = E0FIRELED14OFF, 1 = E0FIRELED14ON | yes | yes |  |
| HANDLE UNLOCK | 0 = E0FIRESRVOFF, 1 = E0FIRESRVON | yes | yes |  |
