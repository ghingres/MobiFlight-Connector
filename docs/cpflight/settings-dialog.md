# CPFlight panels dialog

Where a user adds, enables and removes CPFlight panels. It sits on the Controller Management page
(Extras > Controller Management), in the page header next to the HID and MIDI support switches, as the
**CPFlight panels** button.

The old Peripherals tab of the classic settings dialog held this list until upstream removed that tab
(Controller Management, PR 3714). The dialog follows upstream's rules in
`docs/controller-management/decisions.md` (D2, D3): the user edits a draft in React, Apply sends it to the backend,
and the backend stores it and confirms with a state update.

## What the user can do

- **Add a panel.** Pick the device family (from the configuration file, see [config-file.md](config-file.md);
  mode control panels and control display units), then the model (the models come from the device description files in the
  `Joysticks` folder: MCP737EL, MCP737NG, MCP737PRO and CDU737PRO), then the connection. A model that the catalogue does not
  list, such as one from a user's own device file, sits in an **Other models** group. The connection: a USB serial port or a TCP/IP address. The EL and NG
  connect by USB only; the PRO can use either (see [mcp737-models.md](mcp737-models.md)). The TCP/IP choice is
  disabled for a USB-only model, and the USB choice for the CDU737PRO, which has TCP/IP only. Serial ports that look like a CPFlight panel
  (an FTDI USB serial chip) are listed first. A TCP/IP panel needs a host name or IP address and a TCP port; the
  address and port start with the catalogue's defaults for the model (the MCP737PRO: 192.168.1.40 and 4500, from the
  PRO2 and PRO3 quick start; other CPFlight devices differ). Changing the model replaces a suggestion with the new
  model's, but never an address or port the user typed.
  A TCP/IP panel also has a **connect timeout** in seconds (1 to 60, default 5): how long MobiFlight waits for the
  name lookup and the connection before it reports a failure and tries again.
- **Choose the side of a CDU.** A model with sides (the CDU737PRO: captain or first officer) has a **Side** list in the form and in its
  row. It decides which pages the CDU shows and which keys it expects, and must match the side set in the menu of the CDU.
- **Enable or disable** a panel with its switch, or **remove** it.
- **Detect CPFlight panels automatically.** Probes unknown serial ports at start-up for a CPFlight panel. Off by default.
- **Clear stored values.** Some panels (radio panels) report values such as frequencies. MobiFlight keeps the last
  value of each in memory until it closes. This button forgets them at once; it needs no Apply and restarts nothing.
  The panels send a new value whenever one changes.
- **Capture traffic.** A checkbox on every panel row. When it is stored on, the panel records its traffic in a file
  and the dialog shows a **Capturing traffic** section with a note box, a **Mark** button and an **Open capture
  folder** button. See [capture.md](capture.md).
- **Reset a panel.** The **Reset** button on a panel row ends that panel's session (K999) and starts it again about half
  a second later. K999 switches off every LED the firmware does not drive itself, and the config's LED states are sent
  again once the panel is ready, so the panel returns to a known state without ending the MobiFlight session. It works
  while a config runs, because it is the way out of unusual panel behaviour; it takes about 10 seconds until the panel
  is ready again. Other panels are not touched. It needs no Apply.
- **Windows for input tests.** Below the output test, a block lists the outputs some window names in its `BeforeTest` or
  `AfterTest` list (V/S WINDOW, V/S, SPEED WINDOW) with an On and an Off button, for a capture without the checklist:
  switch the window on, mark the note, turn the knob. The knob steps of the checklist do the same by themselves (the
  V/S window and LED go on and the window shows its start value), and clear the window when the step ends. An output
  stays as it was left.
- **Output test.** On a capturing panel, the **Output test** block switches the panel's plain LEDs on one at a time
  (from the device file: `Kind` `Led` with `VerifyAfterSend`; not the backlight, lamp test, battery, windows or
  special outputs) and asks "Lit", "Not lit" or "Something else". Each answer is written to the capture file as
  `STEP out i/N <id>: lit|not lit|other`, next to the command that was sent. After the LEDs, every seven-segment window
  shows the values of its `TestValues` (the device file lists them; two per window on the EL) and keeps the last one when
  the test ends: press Reset panel to return the panel to its firmware defaults, or start a config. A window is answered
  with Yes or No (No offers a box for what the window showed); a window that needs outputs (the V/S window and LED) has
  them switched on first, and off again when its test is over (`BeforeTest` and `AfterTest`). The test starts only with a deliberate
  press, is refused while a config or the test mode is running (the config owns the LEDs then), and every LED it
  touched goes back to what the config wanted when the test ends, is stopped, the panel is reset or the dialog closes (the
  windows are not put back, see above).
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

## Problem codes

When the list breaks a rule, the frontend shows the problem next to the panel before Apply, and the backend sends a
code for each one it refuses. The codes are part of the message contract: the names must match `CpFlightProblemCode`
(`src/MobiFlightCpFlight/Session/CpFlightProblem.cs`), `CpFlightProblemCode` in `frontend/src/lib/cpflight.ts` and the keys
under `ControllerManagement.CpFlight.Problems` in the locale files. Adding a code means adding it in all of them.

| Code | Meaning |
|---|---|
| `EntryEmpty` | The list holds an empty entry. |
| `NameInvalid` | The name is not 1 to 16 letters, digits, `-` or `_`. |
| `ModelUnknown` | No device file describes the model. |
| `ConnectionNotSupported` | The model cannot be connected that way (for example a USB-only model by TCP/IP). |
| `SideInvalid` | The model does not have the side. No side at all is fine: it means the first one. |
| `NameInUse` | Another panel of the same model has the name. |
| `PortInvalid` | The serial port is not a COM port name such as `COM5`. |
| `HostMissing` | A TCP/IP panel has no host name or address, or it contains spaces. |
| `TcpPortInvalid` | The TCP port is outside 1 to 65535. |
| `TimeoutInvalid` | The connect timeout is outside 1 to 60 seconds. |
| `ConnectionInUse` | Another panel already uses the same port or address. |
| `ListMissing` | The message had no list at all (nothing was changed). |
| `SaveFailed` | The settings file could not be written; the detail says why. |

## Messages

| Message | Direction | Meaning |
|---|---|---|
| `CommandRequestCpFlightSettings` | frontend to backend | The dialog opened: send the settings and a fresh list of serial ports. |
| `CommandUpdateCpFlightSettings` | frontend to backend | Apply: the complete new list of panels and the auto-detect switch. |
| `CommandClearCpFlightValues` | frontend to backend | The Clear stored values button: forget the values the panels reported at their offsets. |
| `CommandAddCpFlightCaptureMark` | frontend to backend | The Mark button: a note (panel model and name, text) for the capture file. Needs no Apply. |
| `CommandOpenCpFlightCaptureFolder` | frontend to backend | The Open capture folder button: show the folder in the file explorer. |
| `CommandRequestCpFlightCaptures` | frontend to backend | While the dialog is open, every 3 seconds: which panels are capturing? |
| `CommandRequestCpFlightChecklist` | frontend to backend | Once per model that has a panel set to capture, and once per connected module (`ModuleId`): send the guided checklist built from the device file. |
| `CpFlightChecklistUpdate` | backend to frontend | The model and the module id (empty for the panel itself), its input steps (each a kind from the table in [capture.md](capture.md) and the name of the control, with the positions, the value or the number the instruction needs) and its output steps (kind Led, the label is the output id). Both lists are empty when the model has no device file. |
| `CommandResetCpFlightPanel` | frontend to backend | The Reset button: end the session of one panel (model and name) with K999 and start it again. Allowed while a config runs. |
| `CommandSetCpFlightTestOutput` | frontend to backend | Output test: switch one LED (model, name, output id, on or off), show a test value in a window (with `Value`), or switch an output a window names in `BeforeTest` or `AfterTest` (with `LeaveAsIs`). Refused while a config runs. |
| `CommandPrepareCpFlightWindow` | frontend to backend | Checklist knob step: prepare a window (its `BeforeTest` outputs and `StartValue`) or clear it (`AfterTest`). Answered with a `CpFlightOutputTestResult` whose output id is the display id. Refused while a config runs. |
| `CommandEndCpFlightOutputTest` | frontend to backend | Output test over: the LEDs it switched go back to what the config wanted. |
| `CommandSetCpFlightTestOutput` (window) | frontend to backend | For a window the same command carries the display id as the output id and a `Value`, one of the test values from `CpFlightChecklistUpdate.DisplaySteps`. |
| `CpFlightOutputTestResult` | backend to frontend | The answer to a switch request: `Ok`, or the reason it was refused: `ConfigRunning`, `NoPanel`, `NotReady` or `NotAllowed`. |
| `CpFlightCaptureUpdate` | backend to frontend | The panels that capture right now: model, name, whether the file is still being written, its file name (no folder) and the connected modules (id and name). Also sent with the settings and after a note. |
| `CpFlightSettingsUpdate` | backend to frontend | Stored panels, auto-detect switch, models (each with its label, its family, the connections it supports, its sides and its TCP defaults), suggested TCP port, serial ports and (when an update was refused) the problems. |

The output test commands, `CommandPrepareCpFlightWindow` and `CpFlightOutputTestResult` carry a `ModuleId` too when they are for a
module chained to the panel.

The handler is `CpFlightSettingsHandler`. The request is answered off the UI thread because listing the serial ports
asks WMI; the update runs on the UI thread because it restarts the HID controller manager, like
`CommandUpdateControllerSettings` does. The clear command also runs off the UI thread: it only empties an in-memory
store (`CpFlightOffsetStore`, owned by `JoystickManager`) that has its own lock. The three capture commands run off the
UI thread too, and so do reset and the output test (each reaches one panel, under that panel's lock): a note is one line written to a file with its own lock, and the other two only read state or start the
file explorer.

## Limits

- **TCP/IP panels are experimental.** CPFlight has not published how they communicate. For the PRO MobiFlight assumes it matches
  USB; for the CDU it follows recordings of CPFlight's software. Neither has been tested on a real unit. The dialog says so when a TCP/IP panel is in the list. See [tcp-connection.md](tcp-connection.md).
- **The timeout of a stored panel cannot be edited.** Remove the panel and add it again with the new timeout.
- MobiFlight logs one line per enabled panel it did not connect, with the reason (for example a model that cannot
  use that connection).
- **Auto-detect applies from the next port scan.** Changing the switch does not trigger a scan by itself.
- Panels are listed as plain CPFlight panels. They show up in the controller list through the HID controller
  support, with the same Enabled switch as other HID controllers.
