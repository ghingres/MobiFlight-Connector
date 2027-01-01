# How the CPFlight support is built

Two projects hold the code:

- `src/MobiFlightCpFlight` knows the CPFlight wire protocol and nothing about MobiFlight. It can be tested on its own.
- `src/MobiFlightConnector/MobiFlight/Joysticks/CpFlight` is the MobiFlight side: the controller a panel becomes, and
  the pieces that connect it to MobiFlight's inputs and outputs.

```
JSON files (device, catalogue, definition)      CPFlight panel (USB or TCP/IP)
        |                                                |
        v                                                v
 loaders and validators            CpFlightSerialTransport / CpFlightTcpTransport
        |                                                |
        |                                      CpFlightSession (the conversation)
        |                                                |
        |                                      CpFlightConnection (keeps it alive)
        |                                    /           |             \
        |                    CpFlightInputMapper  CpFlightOutputWriter  CpFlightOffsetStore
        |                                    \           |
        +-----------------------------------> CpFlightMcp737 (the MobiFlight controller) --- CpFlightModuleController
                                                         |                                    (one per chained module)
                                                         |
                                       JoystickManager, the dialog, configs
```

## The protocol project (`MobiFlightCpFlight`)

| Part | What it does |
|---|---|
| `CpFlightMcp737Protocol`, `CpFlightMessage`, `CpFlightFrameDecoder` | Builds the commands (`L`, `V`, `X`, `Q001`, `K999`) and reads the panel's messages (`K`, `V`, `E0`, the identity lines). Pure functions, no I/O. |
| `CpFlightModuleCatalog`, `CpFlightModuleList` | The ids a panel chain can name in `MOD485` (loaded once from the `Modules` section of `cpflight.config.json`) and the parser that reads them (longest id first, unknown ids skipped, an upgraded `M_` module replaces its standard version). |
| `CpFlightModuleDeviceCatalog`, `CpFlightPlaceholders` | The modules the program can drive: every entry of the module table that links a device file, read once per module with its `Placeholders` filled in. |
| `CpFlightValueFormatter` | Reads and writes the number of a finished value, such as a NAV frequency, by its `Kind`. |
| `CpFlightMcp737DisplayFormatter` | Turns a number from a config into the text a display window accepts (clamping, padding, the sign of V/S), by the `Format` of the display in the device file. |
| `CpFlightSession` | One conversation with a panel, driven by `Poll()`. Starts with `Q001`, recovers from a stale session, tells a state dump from user actions, and raises events (`Ready`, `KeyReceived`, `ValueReceived`, `OffsetValueReceived`, `StateDump`, and `ModulesReported` before the first switch position). No threads or timers: tests give it a fake port and clock. |
| `CpFlightCaptureWriter`, `CpFlightCapturingTransport` | The capture mode: a wrapper around the transport that copies every byte to a capture file (serial number masked, size limited). See `capture.md`. |
| `CpFlightCaptureChecklist` | Builds the guided capture checklist (buttons, switches, selectors, knobs and values) from the device description of a panel or a module, with the numbers of `CpFlightChecklistOptions`. See `capture.md`. |
| `CpFlightSerialTransport`, `CpFlightTcpTransport` | The port or socket under the session (`ICpFlightTransport`). TCP opens in the background (`ICpFlightAsyncOpen`). The serial port writes and closes on a thread of its own (`CpFlightSerialWriter`), because a USB driver can hold a write for many seconds; a write longer than `WriteStallMs` counts as a lost connection, and closing waits at most `CloseWaitMs`. |
| `CpFlightEndpoint`, `CpFlightEndpointList` | A panel the user added (model, name, COM port or host and port) and the rules a list must follow. |
| `CpFlightDeviceDescription` and its loader, validator and documentation generator | What a model has: keys, LEDs, display windows, values. Read from the `device.*.json` files. |
| `CpFlightCduInfo`, `CpFlightCduValidator` | The part of a device file only an Ethernet CDU has: sides, messages, screen and lamps. |
| `CpFlightCduPage`, `CpFlightCduFrameBuilder` | Read a page MobiFlight got (24 x 14 cells) and turn it, and the lamps, into the messages of the CDU, with the texts of the device file. |
| `CpFlightCduKeyDecoder` | Finds the key texts in what the CDU sends. |
| `CpFlightFamilyCatalog`, `CpFlightConfig` | The configuration file `cpflight.config.json`: families, device links, connection defaults and the module table. |
| `CpFlightOffsetStore` | The last value of every offset a panel reported (radio frequencies and so on). One shared instance, memory only. |
| `CpFlightPortLocator`, `CpFlightProbe` | Auto-detect: find USB serial ports that look like a CPFlight panel and ask them with `Q001`, repeated every 250 ms until something answers (at most 4 s). One `Q001` is not enough: a real MCP737EL drops it just after MobiFlight looked for an Arduino on the port. A panel that answers without its model is reset and asked once more. |
| `CpFlightProblem` | The codes the settings dialog uses for what is wrong with a list. |

## The MobiFlight side (`MobiFlight.Joysticks.CpFlight`)

`CpFlightMcp737` is the controller. It is a `Joystick` subclass, but there is no game controller behind it: the
panel is not a HID device. What it shares with the controllers of chained modules is in the base class
`CpFlightController`. The controller is built from three helper classes, and does only what MobiFlight needs from
a controller (listing its buttons, axes and outputs from the joystick definition, raising events, taking one lock):

| Part | What it does |
|---|---|
| `CpFlightConnection` | Owns the transport and the session. Opens a TCP/IP connection in the background, retries a failed connection every 3 seconds, logs a repeating failure once, warns when the panel reports another model than the one chosen, and shuts down cleanly. The other two parts talk to the panel only through it. |
| `CpFlightInputMapper` | Turns keys, switch positions and knob values into the button and axis events MobiFlight expects. A momentary key is a press followed by a release one update later; a switch is a press for ON and a release for OFF; a selector releases the position it leaves and presses the one it enters. A relative knob presses the button of its direction and gives the step on its axis. A knob with a fixed range (weather radar) gives where it stands, and is sent again together with the switches. A finished value (a frequency) gives one axis event each time the panel sends it, also when it comes in two messages (ADF). When the simulator loads an aircraft while a config runs, the program sends every switch position (ON and OFF) again after `SwitchResendMs`; `ExecutionManager` starts that wait, and stopping the config cancels it. |
| `CpFlightOutputWriter` | Keeps what the config wants on the panel, remembers what was sent, and sends the difference when the panel is ready. It sends a changed LED a second time 300 ms later, holds display writes for 500 ms after a knob turn, lets a turned knob own its window, and clears the LEDs at stop. |

The connection can **reset** the panel on request (`CpFlightConnection.Reset`): it ends the session with K999, closes the
transport and waits 500 ms; the normal poll then starts a new session, which restarts the output writer and sends the
config's states again. `CpFlightMcp737.ResetPanel`, `SetTestOutput` and `EndOutputTest` are the entry points for the
dialog's Reset button and output test (see [capture.md](capture.md)); `SetTestOutput` answers with
`CpFlightTestOutputResult`.

### The Ethernet CDU

`CpFlightCdu737Pro` is the controller of a CDU737PRO. It shares `CpFlightController` with the others, but there is no session, so
`CpFlightCduConnection` takes the place of `CpFlightConnection`: it connects, retries every 3 seconds and passes bytes on. Both implement
`ICpFlightLink`, make their transport with `CpFlightTransportFactory` and open it with `CpFlightBackgroundOpen`. `JoystickManager` picks the
class by the device file (a file with a `Screen` is a CDU) and knows both as `ICpFlightPanel`.

- **Pages.** The CDU registers at `ICduWebsocketHub` with the `PageFeed` of its side, as the WinWing CDUs do, so the same scripts feed it. A CPFlight
  CDU has no USB product id to look up a script by, so `ScriptRunner` offers it every CDU script and picks by aircraft.
- **Sending.** A page arrives on another thread and is only stored; the next update compares it with what the CDU shows and sends the areas
  that differ. Pages that arrive between two updates are skipped, except the last.
- **Lamps** are outputs like any LED, and are sent together in one message.
- **Sides.** One device file gives one description per side. The side is stored in the endpoint (`Side`; empty is the first side).

### Chained modules

One panel has one connection, but MobiFlight allows eight axes per controller and the MCP alone uses seven. So every module
that is chained to the panel is a controller of its own (`CpFlightModuleController`), with its own name, serial and button
numbers. An audio panel and a multi radio panel have more than eight axes, so each links two device files and is two controllers (`MoreDevices`). A controller has its own input mapper and output writer, and uses the connection and the lock of the panel.

- **Finding a module.** The panel lists its modules in `MOD485`, before it sends the first switch position. A module that
  is missing from that list is added as soon as a message arrives that only this module can send, unless the module table
  switches that off (`DetectByMessage`).
- **Passing a message on.** `CpFlightMcp737` gives a message to the controller whose device file has the command. Some
  EFIS buttons send the same command on both sides; the first connected module takes it, so the button fires once.
- **Joining MobiFlight.** After the update `CpFlightMcp737` raises `ModulesConnected`, and `JoystickManager` adds the
  controllers. One that the user switched off is shut down and gets no more messages.
- **Names.** The controller name is the `InstanceName` of the device file (`CPFlight EFIS737 CAPT`), the serial is the
  serial of the panel and the module id (`JS-CPFLIGHT-MCP737PRO-1-EFI1`).

Other pieces:

- `CpFlightJoystickDefinitionBuilder` builds the MobiFlight joystick definition from a device file.
- `CpFlightJoystickDefinitions` adds the generated definitions to the ones `JoystickManager` loaded from disk and applies
  the `Mode` of each device file. The generated definitions live in memory only.
- `CpFlightJoystickDefinitionWriter` can write them to files. Its code is commented out on purpose; see
  [json-files.md](json-files.md#writing-the-definitions-to-files).
- `CpFlightSettings` reads and writes the user settings (the panel list, auto-detect).
- `CpFlightAutoDetector` runs the probe on ports MobiFlight does not know.
- `CpFlightSettingsHandler` answers the dialog (see [settings-dialog.md](settings-dialog.md)).
- `JoystickManager` creates one `CpFlightMcp737` per enabled panel and owns the shared `CpFlightOffsetStore`.

## Threads and locks

`JoystickManager`'s timer calls `Update()` of each controller. `Update()` takes the controller's lock, lets the
session read the port, lets the writer send what changed, and collects the events. The events are raised **after** the
lock is released (a panel and its modules share one lock), each one guarded on its own, because a handler may call back into the controller and a handler that
throws must not swallow the events behind it. The three helper classes are not thread safe; they are only called with
that lock held. The offset store has its own lock and raises its change event outside it.

All exceptions in this code are caught, logged and handled where they happen: a bad panel never stops the others.

## Where the data files are read

| File | Read by | When |
|---|---|---|
| `device.*.json` and `cpflight-device.schema.json` | `CpFlightDeviceCatalog` through `CpFlightDeviceDescriptionLoader` | First use, from the `Joysticks` folder |
| the `device.*.json` files that the module table links | `CpFlightModuleDeviceCatalog` | First use |
| `cpflight.config.json` and its schema | `CpFlightFamilyCatalog` | First use |
| `*.joystick.json` with the name of a CPFlight panel (none is shipped) | MobiFlight's own joystick definition loader | At start-up; see `Mode` in [json-files.md](json-files.md#a-joystick-file-on-disk) |

See [json-files.md](json-files.md) for what each file holds and how to change it.
