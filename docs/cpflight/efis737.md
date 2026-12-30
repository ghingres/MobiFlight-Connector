# CPFlight 737 EFIS control panel CAPT

Model name reported by the panel: `EFIS737`.
Generated from `device.efis.json (module EFI1)`. Do not edit this page; edit the JSON file and generate it again.

## Keys

Commands the panel sends. A momentary key is reported when it is released. A two-position switch has one command for each position; both belong to the same switch, which is one button in MobiFlight: on is a press, off is the release. Every position of a selector is a button of its own, which stays pressed while the selector stands on it.

| Command | Button | Label | Kind | Switch | Notes |
|---|---|---|---|---|---|
| B001 | 1 | WXR CAPT | Momentary |  |  |
| B002 | 2 | STA CAPT | Momentary |  |  |
| B003 | 3 | WPT CAPT | Momentary |  |  |
| B004 | 4 | ARPT CAPT | Momentary |  |  |
| B005 | 5 | DATA CAPT | Momentary |  |  |
| B006 | 6 | POS CAPT | Momentary |  |  |
| B007 | 7 | TERR CAPT | Momentary |  |  |
| M005 | 8 | CTR CAPT | Momentary |  |  |
| S008 | 9 | TFC CAPT | Momentary |  |  |
| K044 | 10 | FPV | Momentary |  |  |
| K045 | 11 | MTRS | Momentary |  |  |
| K048 | 12 | MINS RST | Momentary |  |  |
| K049 | 13 | BARO STD | Momentary |  |  |
| M001 | 14 | APP | Position | ND MODE CAPT |  |
| M002 | 15 | VOR | Position | ND MODE CAPT |  |
| M003 | 16 | MAP | Position | ND MODE CAPT |  |
| M004 | 17 | PLN | Position | ND MODE CAPT |  |
| S000 | 18 | 5 | Position | ND RANGE CAPT |  |
| S001 | 19 | 10 | Position | ND RANGE CAPT |  |
| S002 | 20 | 20 | Position | ND RANGE CAPT |  |
| S003 | 21 | 40 | Position | ND RANGE CAPT |  |
| S004 | 22 | 80 | Position | ND RANGE CAPT |  |
| S005 | 23 | 160 | Position | ND RANGE CAPT |  |
| S006 | 24 | 320 | Position | ND RANGE CAPT |  |
| S007 | 25 | 640 | Position | ND RANGE CAPT |  |
| K070 | 26 | VOR | Position | VOR/ADF 1 CAPT |  |
| K072 | 27 | OFF | Position | VOR/ADF 1 CAPT |  |
| K071 | 28 | ADF | Position | VOR/ADF 1 CAPT |  |
| K073 | 29 | VOR | Position | VOR/ADF 2 CAPT |  |
| K075 | 30 | OFF | Position | VOR/ADF 2 CAPT |  |
| K074 | 31 | ADF | Position | VOR/ADF 2 CAPT |  |
| K064 | 32 | RADIO | Position | MINS REF CAPT |  |
| K065 | 33 | BARO | Position | MINS REF CAPT |  |
| K062 | 34 | IN | Position | BARO REF CAPT |  |
| K063 | 35 | HPA | Position | BARO REF CAPT |  |

## Relative encoders

Knobs that report a step: the panel sends the command, the direction (0 is down, 1 is up) and the step as three digits. The axis gives the step with its sign. The button of the direction is pressed once for every message, whatever the step is.

| Command | Label | Axis | Button down | Button up | Notes |
|---|---|---|---|---|---|
| V10 | MINS CAPT | 48 | 36 | 37 | The axis gives the step with its sign. CPFlight's documents disagree on the size of the steps; not yet checked on a panel. |
| V11 | BARO CAPT | 49 | 38 | 39 | As MINS. |
