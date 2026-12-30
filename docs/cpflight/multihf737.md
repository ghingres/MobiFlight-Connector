# CPFlight 737 multi radio panel MULTI1, HF part

Model name reported by the panel: `MULTI737`.
Generated from `device.multihf.json (module M_VHF1)`. Do not edit this page; edit the JSON file and generate it again.

## Knob positions

Knobs with a fixed range: the panel sends the command followed by where the knob stands, also at the start. The position is sent to the simulator again when a config starts and when an aircraft is loaded. A number above "Off above" means that the knob is switched off: its button is released and the axis keeps its last value.

| Command | Label | Axis | Off above | On button | Notes |
|---|---|---|---|---|---|
| MULTI1ENC0_ | HF SENS | 48 |  |  | 0 to 100 in steps of 5. |

## Values

Finished values the panel sends in one go: the command followed by the number. The axis gives the value. A value with limits can also be written by a config, as a display with the id of the value.

| Id | Label | Command | Kind | Axis | Written | Notes |
|---|---|---|---|---|---|---|
| HF 1 ACTIVE | HF 1 ACTIVE | HF1A | PlainNumber | 49 | no | Four digits as the panel sends them; CPFlight does not say how to read them. |
| HF 1 STANDBY | HF 1 STANDBY | HF1S | PlainNumber | 50 | no | Four digits as the panel sends them; CPFlight does not say how to read them. |
| HF 2 ACTIVE | HF 2 ACTIVE | HF2A | PlainNumber | 51 | no | Four digits as the panel sends them; CPFlight does not say how to read them. |
| HF 2 STANDBY | HF 2 STANDBY | HF2S | PlainNumber | 52 | no | Four digits as the panel sends them; CPFlight does not say how to read them. |
