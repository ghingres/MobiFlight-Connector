# CPFlight MCP737PRO mode control panel (PRO, PRO2, PRO3)

Model name reported by the panel: `MCP737PRO`.
Generated from `device.mcp737pro.json`. Do not edit this page; edit the JSON file and generate it again.

## Keys

Commands the panel sends. A momentary key is reported when it is released. A two-position switch has one command for each position; both belong to the same switch, which is one button in MobiFlight: on is a press, off is the release.

| Command | Button | Label | Kind | Switch | Notes |
|---|---|---|---|---|---|
| K010 | 10 | SPD INTV | Momentary |  | Momentary. Speed intervention. Reported when the button is released. |
| K012 | 12 | ALT INTV | Momentary |  | Momentary. Altitude intervention. Reported when the button is released. |
| K017 | 17 | FD F/O ON | SwitchOn | FD F/O |  |
| K018 |  | FD F/O OFF | SwitchOff | FD F/O |  |
| K019 | 19 | A/T ARM | SwitchOn | A/T ARM | Toggle switch with an electromagnet. When the sim disconnects the auto-throttle (see A/T DISENGAGE) the switch snaps off, and the panel is expected to report that as A/T OFF. Not yet checked on hardware. |
| K020 |  | A/T OFF | SwitchOff | A/T ARM |  |
| K021 | 21 | N1 | Momentary |  |  |
| K022 | 22 | SPEED | Momentary |  |  |
| K023 | 23 | C/O | Momentary |  |  |
| K024 | 24 | LVL CHG | Momentary |  |  |
| K025 | 25 | HDG SEL | Momentary |  | Reported on release. On the MCP737PRO the heading knob is two concentric knobs: the outer ring sets the bank angle limit (reported as V09, see BANK ANGLE) and the inner knob sets the heading. The V09 message from the outer ring is expected but not yet checked on hardware; a V09 message is seen in the startup dump. |
| K026 | 26 | VNAV | Momentary |  |  |
| K027 | 27 | LNAV | Momentary |  |  |
| K028 | 28 | VOR LOC | Momentary |  |  |
| K029 | 29 | APP | Momentary |  |  |
| K030 | 30 | ALT HLD | Momentary |  |  |
| K031 | 31 | V/S | Momentary |  |  |
| K032 | 32 | CMD A | Momentary |  |  |
| K033 | 33 | CMD B | Momentary |  |  |
| K034 | 34 | CWS A | Momentary |  |  |
| K035 | 35 | CWS B | Momentary |  |  |
| K037 | 37 | FD CAPT ON | SwitchOn | FD CAPT |  |
| K038 |  | FD CAPT OFF | SwitchOff | FD CAPT |  |
| K040 | 40 | A/P DISENGAGE (pulled) | SwitchOn | A/P DISENGAGE |  |
| K041 |  | A/P DISENGAGE (normal) | SwitchOff | A/P DISENGAGE |  |
| K121 | 121 | TO/GA (external) | Momentary |  |  |

## Outputs

LEDs and functions the host sets, with the command for each state. "Repeat" means the command is sent a second time shortly after, to cover a command the panel missed. "Clear at stop" means the output is turned off when the config stops.

| Id | State to command | Repeat | Clear at stop | Notes |
|---|---|---|---|---|
| N1 | 0 = L1121, 1 = L0121 | yes | yes |  |
| SPEED | 0 = L1122, 1 = L0122 | yes | yes |  |
| LVL CHG | 0 = L1124, 1 = L0124 | yes | yes |  |
| HDG SEL | 0 = L1125, 1 = L0125 | yes | yes |  |
| VNAV | 0 = L1126, 1 = L0126 | yes | yes |  |
| LNAV | 0 = L1127, 1 = L0127 | yes | yes |  |
| VOR LOC | 0 = L1128, 1 = L0128 | yes | yes |  |
| APP | 0 = L1129, 1 = L0129 | yes | yes |  |
| ALT HLD | 0 = L1130, 1 = L0130 | yes | yes |  |
| V/S | 0 = L1131, 1 = L0131 | yes | yes |  |
| CMD A | 0 = L1132, 1 = L0132 | yes | yes |  |
| CMD B | 0 = L1133, 1 = L0133 | yes | yes |  |
| CWS A | 0 = L1134, 1 = L0134 | yes | yes |  |
| CWS B | 0 = L1135, 1 = L0135 | yes | yes |  |
| MA FD F/O | 0 = L1117, 1 = L0117 | yes | yes |  |
| MA FD CAPT | 0 = L1137, 1 = L0137 | yes | yes |  |
| LAMP TEST | 0 = L1188, 1 = L0188 | no | yes | Lights every LED and display segment while on. Sent once; sending it again would restart the test. |
| BACKLIGHT | 0 = L1198, 1 = L0198 | no | yes | Panel backlight. Sent once; sending it again has no effect. |
| IAS/MACH MODE | 0 = L1155, 1 = L1055 | no | yes | 0 = IAS (L1155), anything else = Mach (L1055). The panel keeps a separate value for each mode, so the speed window is written again after every change. |
| SPEED LETTER | 0 = L1196, 1 = L0196, 2 = L2196 | no | yes | 0 = no letter (L1196), 1 = flashing A (L0196), 2 or more = flashing B (L2196). |
| A/T DISENGAGE | 0 = nothing sent, 1 = L0097 | no | no | 1 sends L0097, which disconnects the auto-throttle: the electromagnet makes the A/T ARM switch snap off. 0 sends nothing. |
| BATTERY | 0 = L1195, 1 = L0195 | no | no | 0 = cold and dark (L1195), anything else = lit (L0195). Needs the panel setting bAt = On. |
| SPEED WINDOW | 0 = X1002, 1 = X1102 | no | no | 0 blanks the speed window (X1002), anything else shows it (X1102). The window keeps its value and its knob while blank. |
| V/S WINDOW | 0 = X1005, 1 = X1105 | no | no | 0 blanks the vertical speed window (X1005), anything else shows it (X1105). LED 31 controls the same window; the last command wins. |

## Encoders

Knobs and selectors that report a number: the panel sends the command followed by the value (not a number of clicks). A knob drives the window that has the same command.

| Command | Label | Axis | Window | Notes |
|---|---|---|---|---|
| V01 | COURSE CAPT | 48 | LCD COURSE CAPT |  |
| V02 | IAS/MACH | 49 | LCD SPEED |  |
| V03 | HEADING | 50 | LCD HEADING |  |
| V04 | ALTITUDE | 51 | LCD ALTITUDE |  |
| V05 | VERTICAL SPEED | 52 | LCD VERTICAL SPEED |  |
| V06 | COURSE F/O | 53 | LCD COURSE FO |  |
| V09 | BANK ANGLE | 54 | none | The bank angle limit selector, reported as V09. The panel has no window the host can write for it. |

## Displays

Numeric windows. The host writes one by sending the command followed by the value.

| Command | Id | Label | Notes |
|---|---|---|---|
| V01 | LCD COURSE CAPT | COURSE CAPT |  |
| V02 | LCD SPEED | IAS/MACH | Shows only while the speed window is on (the SPEED WINDOW output). |
| V03 | LCD HEADING | HEADING |  |
| V04 | LCD ALTITUDE | ALTITUDE |  |
| V05 | LCD VERTICAL SPEED | VERTICAL SPEED | Shows only while the V/S window is on (the V/S WINDOW output, or the V/S LED, which controls the same window). |
| V06 | LCD COURSE FO | COURSE F/O |  |
