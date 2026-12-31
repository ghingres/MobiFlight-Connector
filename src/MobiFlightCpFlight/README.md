# CPFlight MCP737 support for MobiFlight (EL, NG and PRO)

Status: the **MCP737EL** is tested on hardware (firmware 116, USB serial, FTDI 0403:6001, 38400 8N1). The **MCP737NG** and **MCP737PRO** have device files and the same commands, but are **not tested on hardware**: the PRO is known from a startup capture (firmware 117), the NG from CPFlight's documentation. TCP/IP is experimental. See `docs/cpflight/mcp737-models.md`.

## Setup
1. Connect the MCP737 (EL, NG or PRO) by USB. Close CPFlight's FS_COM and TestCPflightHardware: only one program can own the COM port. If the port is held elsewhere, MobiFlight logs "Access to the path 'COMn' is denied".
2. Add the panel in Controller Management > **CPFlight panels** (pick the model and the serial port), or switch on **auto-detect** (off by default). The controller appears as `JS-CPFLIGHT-<MODEL>-<endpoint name>`, for example `JS-CPFLIGHT-MCP737EL-1`.
3. MobiFlight never offers or installs Arduino firmware on a configured CPFlight port (`MobiFlightModule.TYPE_CPFLIGHT`); a panel that is not added yet can still look like an Arduino, because both use an FTDI chip.
4. A MCP737PRO can also be added by TCP/IP (host, port, connect timeout). This is experimental: see `docs/cpflight/tcp-connection.md`.

In the dialog you pick a device family, then the model, then the connection. The TCP/IP address and port start with the model's defaults from `cpflight.config.json` (see `docs/cpflight/config-file.md`). **Clear stored values** in the same dialog forgets the values that panels reported at offsets (radio frequencies and so on); it takes effect at once.

## The Ethernet CDU (CDU737PRO)
- Add it by TCP/IP (port 6000) and choose the side, captain or first officer. Set the same side in the menu of the CDU. The controller is `JS-CPFLIGHT-CDU737PRO-<endpoint name>`.
- It shows the pages the MobiFlight CDU scripts send, has all keys as buttons, and seven lamps as outputs.
- **Not tested on a real CDU.** The screen and lamp format comes from recordings of CPFlight's software. The way the keys arrive is assumed from CPFlight's key list, the names of lamps 2 to 7 and the bytes of the up and down arrows are guesses, reverse text is shown as normal text, and amber, cyan, yellow, blue, khaki and red show as white because no code is known. The guesses are marked in `device.cdu737pro.json` (search for GUESS and NOT KNOWN), and all of it can be changed there. See `docs/cpflight/tcp-connection.md`.

## Inputs
- Buttons: momentary buttons (SPD INTV, ALT INTV, N1, SPEED, C/O, mode buttons, external TO/GA = K121) and the four switches (FD Capt, FD F/O, A/T, A/P disengage; press = ON, release = OFF).
- Switch positions after loading: MobiFlight sends the switches that are ON when a config starts. If the simulator loads its aircraft later, the panel sends all switch positions again, ON and OFF, a few seconds after that (`SwitchResendMs` in the device file, 5 seconds). This needs MobiFlight's auto retrigger setting. Use separate ON and OFF actions for a switch, not a toggle: a toggle would flip each time the position is sent.
- Switches and "Scan for input": MobiFlight's scan only accepts a PRESS, so it detects a switch only when you move it to ON. To configure both positions, scan once with the switch moved to ON, then set the **On Press** action for ON and the **On Release** action for OFF in the same input config. Knobs are detected on the first click.
- Momentary buttons: the panel reports a button when it is released. MobiFlight raises a press followed by a release one update later. Presses closer than about 250 ms are lost by the panel. Hold/repeat events from MobiFlight are harmless.
- Six analog inputs, one per knob (V01 to V06). The value is the display value sent by the panel; use `@` in the input action.
- Speed (V02) is a single input: `250` in IAS mode, `0.78` in Mach mode.
- Heading and courses wrap 359 to 000; other knobs stop at their limits.
- Switch positions are taken from the panel at startup and after a battery restore.

## Outputs
- **Panel LEDs never light by themselves.** Pressing a button (for example N1) only sends the key to MobiFlight; the panel does not light the button's LED. Your config must set the LED, ideally from the simulator's mode state (the autopilot mode is on or off) rather than from the press. The same applies to the flight director MA lamps: they do not follow the FD switches unless your config does it. The only LED the panel drives itself is the A/T ARM LED, from the A/T switch position. The panel also does not switch IAS/Mach on the C/O key: your config sends the IAS/Mach mode and value.
- LEDs (state 0/1): mode button LEDs, MA lamps, V/S, lamp test, backlight. Speed window letter A/B, IAS/Mach mode, A/T disengage as multi-state outputs.
- Displays: six `LcdDisplay` entries. The adapter clamps: IAS 100-400, Mach .40-.99, altitude 0-50000 (kept in hundreds), V/S +/-6000 (hundreds, always signed), heading/course 000-359. Invalid values are ignored by the panel.
- **The firmware may change what you write.** The panel can alter, round down or ignore a value even though it accepts the command. In firmware 116: altitude and V/S are truncated towards zero to hundreds and the panel stores the truncated value (altitude 12399 shows 12300; V/S +0750 shows +0700, -0150 shows -0100); speed values outside the knob range (for example 401-500) are shown although the knob stops at 100-400; out-of-range, blank and non-numeric values are ignored and the window keeps its old value; no value blanks a window. After a write, the next knob click continues from the stored (truncated) value, so MobiFlight does not write knob values straight back. This behaviour was tested on **firmware 116 of the MCP737EL only** and may change in later firmware versions (124 is not yet tested). The firmware version is logged at connect.
- **A turned knob owns its window.** After you turn a knob, MobiFlight does not write the config's old value back over it. The window keeps the knob's value until your config asks for a different value than it asked for at the turn (a config that follows the knob through a variable does, and the value it echoes is not written back). When the simulator ignores a knob change, or none is connected, the window therefore keeps the knob's value and does not snap back. A config that stops writes nothing back either.
- Commands sent before the panel is ready (about 7.6 s after connect) are dropped by the panel, so MobiFlight replays the desired state once when the panel is ready.

## Cold and dark (battery)
- Output LED 95: 0 = dark, 1 = lit. It only works if the panel's own preference **bAt** is On. Set it on the panel, with no software running: hold C/O for more than 1 s, N1 = next item, SPEED = toggle, C/O = save and exit. With bAt Off the command is ignored; MobiFlight logs a note when connecting but cannot read this setting.
- MobiFlight sends the battery command only when the state changes.
- **Your config or script is responsible for the LEDs.** It must not send LED-on commands while cold and dark is enabled, until it is disabled.
- After cold and dark is enabled and then disabled, **all LEDs are unlit** unless your config sends them again. Resend every LED that should be lit when you disable cold and dark. An LED lit while dark stays lit.
- The V/S window can reappear after a battery cycle even though the V/S LED is off; resend the V/S LED state.
- While dark the panel reports nothing. Knob turns are counted and switch changes are seen when it comes back; MobiFlight then raises the changed switches and the changed knob value. Button presses made while dark are lost.

## Panel chains (MOD485)
- A PRO chain names its modules in one `MOD485` message, for example `MOD485EFI1EFI2NAV1M_NAV1`. The ids have no separator and are 4 to 7 characters long, so MobiFlight reads them with a table of known ids (longest match first). An id the table does not know is logged once and skipped; the ids after it are still read.
- Some modules exist in two versions, the original and an upgraded one with `M_` in front (`NAV1` and `M_NAV1`). When both are listed, the upgraded one is used, as CPFlight's own test program does. The log says so.
- A chain with many modules sends a `MOD485` line of about 120 bytes. Messages up to 512 bytes are accepted (the limit was 64 before, which dropped the module list of a large chain).
- Each module with a device file becomes a MobiFlight controller of its own (`JS-CPFLIGHT-MCP737PRO-1-EFI1`), on the connection of the panel. It appears a few seconds after the panel, when the panel has listed its modules. Most modules have a device file; `docs/cpflight/config-file.md` lists them ("Modules with a device file"). They are written from CPFlight's documents and **not tested on hardware**. Setting a frequency on a radio gives one event with the frequency in MHz (kHz for ADF), and a config can write it back; a COM frequency covers the 25 kHz channels, not every 8.33 kHz channel. The transponder does the same with its code. The MINS and BARO knobs of an EFIS give the step on an axis (`$+@` in an input action) and press a button for each direction, see "Relative encoders" in `docs/cpflight/adding-a-device.md`. The knobs of the weather radar, the audio panel and the instrument panel give where they stand ("Position knobs"). An audio panel is two controllers, because it has 14 of them, and so is a multi radio panel (M_VHF1, M_VHF2); its HF and VHF 3 frequencies are the bare digits the panel sends. The multi-mode NAV panels (M_NAV1, M_NAV2) only send keys, so a config builds the frequency and writes it to their windows as a text such as `ILS 109.50`. The log only names the modules without a file. See "Chained modules" in `docs/cpflight/architecture.md`.

## Capturing traffic (for devices the developers do not own)
- A panel entry can be set to capture its traffic: every byte in both directions goes, with timestamps, to a file in the `CpFlightCaptures` folder next to `log.txt`, together with notes about what the owner was doing. The serial number is masked, no address or user name is written, and the file is limited to 20 MiB. Nothing is uploaded.
- In the CPFlight panels dialog, tick **Capture traffic** on a panel and Apply. A **Capturing traffic** section then shows the recording status, a note box with a **Mark** button (a note lands in the file at that moment) and an **Open capture folder** button. Below the note box a guided checklist, generated from the device file, walks through every button, switch, selector, knob and value; each Done or Skip writes a `STEP` note to the file. Every module connected to the panel has a checklist and an output test of its own, chosen in the list **Panels to test**. See `docs/cpflight/capture.md`.

- A **Reset** button on each panel row ends the panel's session (K999) and starts it again, which switches off every LED the firmware does not drive itself and sends the config's LED states again. It works while a config runs. On a capturing panel an **Output test** lights the plain LEDs one at a time and asks whether each one is lit; the seven-segment windows are tested with two values each (Yes or No, with a note on No). The answers go to the capture file (only while no config runs). The windows keep their last test value afterwards: press Reset panel to return the panel to its firmware defaults, or start your config. What the test shows in each window, and what a window needs switched on before and off after (the V/S window and LED), are fields of the display in the device file (`TestValues`, `StartValue`, `BeforeTest`, `AfterTest`), not code. The knob steps of the checklist switch the V/S window on by themselves, and a **Windows for input tests** block offers On and Off switches for a free capture.

## Connecting and recovery
- If MobiFlight or the PC stopped without closing the panel, or the USB cable was replugged, the panel is still in its old session. MobiFlight detects this and recovers automatically (about 2.4 s extra). A normal connect pays no extra time.
- Windows releases a serial port a moment after it was closed. When MobiFlight restarts its controllers (for example after Apply) and the new connection finds the port busy, it tries again up to 3 times, 200 ms apart, before it reports "another program is using the port".
- Unplugging the cable keeps the controller in the list. MobiFlight retries every 3 seconds and reconnects (with the stale-session recovery above) when the port is back. A port held by another program is logged once and retried. A port that stops accepting commands (the USB driver holds a write) is treated the same way after 2 seconds; it cannot freeze MobiFlight or keep it from closing. If it does not recover, unplug the USB cable and plug it in again.

## Known limits
- Tested on the MCP737EL, firmware 116, only. The MCP737NG and MCP737PRO (USB and TCP/IP) are described by device files but have not been run on hardware.
- Firmware 124, sessions longer than about 16 minutes and USB-only powered panels are not covered.
- Only the mode control panel and the chained modules with a device file are supported. The module list a panel chain reports in its `MOD485` message is read into known modules (EFIS, radios, ATC, MIPs, audio, radar and so on) and unknown ids are logged and ignored, but BRT2 and BRTINT1 have no device file, because we have no command list for them, and neither do the overhead panels, which are standalone Ethernet devices.

## Documentation
- `docs/cpflight/architecture.md`: how the code is built (connection, input mapper, output writer, session, offset store).
- `docs/cpflight/json-files.md`: every JSON file of the project and the instructions for changing it (the device files, the configuration file, and how the joystick definitions are generated). These pages also ship with the program, in `Joysticks/cpflight/docs` next to the JSON files, with a start-here `README.md` in `Joysticks/cpflight`.
- `docs/cpflight/adding-a-device.md`: add or change a device file, including the fields the joystick definition is generated from.
- `docs/cpflight/config-file.md`: the configuration file: families, device links, connection defaults and the module ids of a panel chain.
- `docs/cpflight/settings-dialog.md`: the CPFlight panels dialog, its rules and **problem codes**.
- `docs/cpflight/mcp737-models.md`, `mcp737el.md`, `mcp737ng.md`, `mcp737pro.md`: the models and their generated reference pages.
- `docs/cpflight/tcp-connection.md`: the experimental TCP/IP connection and its log lines.
- `docs/cpflight/cdu737pro.md`: the generated reference page of the Ethernet CDU.
- `docs/cpflight/capture.md`: capturing a panel's traffic and what the capture file contains.
