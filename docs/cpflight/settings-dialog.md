# CPFlight panels dialog

Where a user adds, enables and removes CPFlight panels. It sits on the Controller Management page
(Extras > Controller Management), in the page header next to the HID and MIDI support switches, as the
**CPFlight panels** button.

The old Peripherals tab of the classic settings dialog held this list until upstream removed that tab
(Controller Management, PR 3714). The dialog follows upstream's rules in
`docs/controller-management/decisions.md` (D2, D3): the user edits a draft in React, Apply sends it to the backend,
and the backend stores it and confirms with a state update.

## What the user can do

- **Add a panel.** Pick the model (the models come from the device description files in the `Joysticks` folder:
  MCP737EL, MCP737NG and MCP737PRO) and the connection: a USB serial port or a TCP/IP address. The EL and NG
  connect by USB only; the PRO can use either (see [mcp737-models.md](mcp737-models.md)). The TCP/IP choice is
  disabled for a USB-only model. Serial ports that look like a CPFlight panel
  (an FTDI USB serial chip) are listed first. A TCP/IP panel needs a host name or IP address and a TCP port; the
  suggested port is 4500, the default of the MCP737PRO3 (other CPFlight devices differ: the CDU737PRO uses 6000).
- **Enable or disable** a panel with its switch, or **remove** it.
- **Detect CPFlight panels automatically.** Probes unknown serial ports at start-up for a CPFlight panel. Off by default.
- **Apply changes.** The backend checks the whole list, stores it and restarts HID controller support, which connects
  the CPFlight panels. Cancel (or closing the dialog) with unapplied changes asks before discarding.

## Rules the list must follow

The frontend checks these while the user edits; the backend checks them again before it stores anything
(`CpFlightEndpointList.Validate`). A refused list is not stored, and the dialog shows the reasons.

| Rule | Why |
|---|---|
| The name is 1 to 16 letters, digits, `-` or `_`. | It becomes part of the controller serial (`JS-CPFLIGHT-<MODEL>-<name>`) that configs refer to. |
| The name is unique within a model. | The controller serial must be unique. |
| The model has a device description file. | Without one there is nothing to connect. |
| The model supports the connection (`Connections` in its device file). | The EL and NG are USB only. |
| A serial port looks like `COM5`, a TCP port is 1 to 65535, a host has no spaces. | Basic sanity. |
| No two panels use the same COM port, or the same host and TCP port. | One connection per panel. |

## Messages

| Message | Direction | Meaning |
|---|---|---|
| `CommandRequestCpFlightSettings` | frontend to backend | The dialog opened: send the settings and a fresh list of serial ports. |
| `CommandUpdateCpFlightSettings` | frontend to backend | Apply: the complete new list of panels and the auto-detect switch. |
| `CpFlightSettingsUpdate` | backend to frontend | Stored panels, auto-detect switch, models (each with its label and the connections it supports), suggested TCP port, serial ports and (when an update was refused) the problems. |

The handler is `CpFlightSettingsHandler`. The request is answered off the UI thread because listing the serial ports
asks WMI; the update runs on the UI thread because it restarts the HID controller manager, like
`CommandUpdateControllerSettings` does.

## Limits

- **TCP/IP panels are saved but cannot connect yet.** The session code only connects serial endpoints
  (`CpFlightSettings.GetConnectableEndpoints`). The dialog says so when a TCP/IP panel is in the list, and MobiFlight
  logs one line per panel it did not connect. The TCP transport and its connection diagnostics are the next step.
- **Auto-detect applies from the next port scan.** Changing the switch does not trigger a scan by itself.
- Panels are listed as plain CPFlight panels. They show up in the controller list through the HID controller
  support, with the same Enabled switch as other HID controllers.
