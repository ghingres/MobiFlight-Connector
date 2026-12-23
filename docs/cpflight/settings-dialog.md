# CPFlight panels dialog

Where a user adds, enables and removes CPFlight panels. It sits on the Controller Management page
(Extras > Controller Management), in the page header next to the HID and MIDI support switches, as the
**CPFlight panels** button.

The old Peripherals tab of the classic settings dialog held this list until upstream removed that tab
(Controller Management, PR 3714). The dialog follows upstream's rules in
`docs/controller-management/decisions.md` (D2, D3): the user edits a draft in React, Apply sends it to the backend,
and the backend stores it and confirms with a state update.

## What the user can do

- **Add a panel.** Pick the device family (from the family catalogue, see [family-catalogue.md](family-catalogue.md);
  today only the mode control panels), then the model (the models come from the device description files in the
  `Joysticks` folder: MCP737EL, MCP737NG and MCP737PRO), then the connection. A model that the catalogue does not
  list, such as one from a user's own device file, sits in an **Other models** group. The connection: a USB serial port or a TCP/IP address. The EL and NG
  connect by USB only; the PRO can use either (see [mcp737-models.md](mcp737-models.md)). The TCP/IP choice is
  disabled for a USB-only model. Serial ports that look like a CPFlight panel
  (an FTDI USB serial chip) are listed first. A TCP/IP panel needs a host name or IP address and a TCP port; the
  address and port start with the catalogue's defaults for the model (the MCP737PRO: 192.168.1.40 and 4500, from the
  PRO2 and PRO3 quick start; other CPFlight devices differ). Changing the model replaces a suggestion with the new
  model's, but never an address or port the user typed.
  A TCP/IP panel also has a **connect timeout** in seconds (1 to 60, default 5): how long MobiFlight waits for the
  name lookup and the connection before it reports a failure and tries again.
- **Enable or disable** a panel with its switch, or **remove** it.
- **Detect CPFlight panels automatically.** Probes unknown serial ports at start-up for a CPFlight panel. Off by default.
- **Clear stored values.** Some panels (radio panels) report values such as frequencies. MobiFlight keeps the last
  value of each in memory until it closes. This button forgets them at once; it needs no Apply and restarts nothing.
  The panels send a new value whenever one changes.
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
| The connect timeout of a TCP/IP panel is a whole number from 1 to 60. | A timeout of zero would never connect; a very long one hides a wrong address. |
| No two panels use the same COM port, or the same host and TCP port. | One connection per panel. |

## Messages

| Message | Direction | Meaning |
|---|---|---|
| `CommandRequestCpFlightSettings` | frontend to backend | The dialog opened: send the settings and a fresh list of serial ports. |
| `CommandUpdateCpFlightSettings` | frontend to backend | Apply: the complete new list of panels and the auto-detect switch. |
| `CommandClearCpFlightValues` | frontend to backend | The Clear stored values button: forget the values the panels reported at their offsets. |
| `CpFlightSettingsUpdate` | backend to frontend | Stored panels, auto-detect switch, models (each with its label, its family, the connections it supports and its TCP defaults), suggested TCP port, serial ports and (when an update was refused) the problems. |

The handler is `CpFlightSettingsHandler`. The request is answered off the UI thread because listing the serial ports
asks WMI; the update runs on the UI thread because it restarts the HID controller manager, like
`CommandUpdateControllerSettings` does. The clear command also runs off the UI thread: it only empties an in-memory
store (`CpFlightOffsetStore`, owned by `JoystickManager`) that has its own lock.

## Limits

- **TCP/IP panels are experimental.** CPFlight has not published the TCP/IP protocol. MobiFlight assumes it matches
  the USB one. The dialog says so when a TCP/IP panel is in the list. See [tcp-connection.md](tcp-connection.md).
- **The timeout of a stored panel cannot be edited.** Remove the panel and add it again with the new timeout.
- MobiFlight logs one line per enabled panel it did not connect, with the reason (for example a model that cannot
  use that connection).
- **Auto-detect applies from the next port scan.** Changing the switch does not trigger a scan by itself.
- Panels are listed as plain CPFlight panels. They show up in the controller list through the HID controller
  support, with the same Enabled switch as other HID controllers.
