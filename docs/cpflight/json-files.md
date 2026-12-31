# The JSON files of the CPFlight support

Everything that differs between CPFlight models is data, not code. Four kinds of file live in
`src/MobiFlightConnector/Joysticks/cpflight` (installed in the `Joysticks` folder next to the program). This page says
what each is for and which instructions to follow when you change it.

These pages ship with the program: the build copies them to `Joysticks/cpflight/docs`, next to the files they describe,
and `Joysticks/cpflight/README.md` says where to start. The pages in the repository (`docs/cpflight`) are the one source.

| File | One per | Read by | Instructions |
|---|---|---|---|
| `cpflight.config.json` and `cpflight-config.schema.json` | project | The CPFlight code | [config-file.md](config-file.md) |
| `device.<name>.json` (for example `device.mcp737el.json`) | model | The CPFlight code | [adding-a-device.md](adding-a-device.md) |
| `device.<name>.json` of a chained module (`device.efis.json` and so on; all are in [the table](config-file.md#modules-with-a-device-file)) | kind of module | The CPFlight code | the same page, and [config-file.md](config-file.md#one-file-for-several-modules) |
| `cpflight-device.schema.json` | project | The loader, to check every device file | the same page |

There is no `*.joystick.json` file for a CPFlight panel: MobiFlight's joystick definition is generated from the device
file, see [below](#the-mobiflight-joystick-definition).

`cpflight.config.json` is the entry point: it lists the families and models, links each model to its device file and
holds the table of module ids that a chained panel reports in its `MOD485` message. A device file does not repeat any of
that.

The schema is deliberately not called `device.schema.json`: the loader reads every file that matches `device.*.json` as
a device file.

The schemas are the exact reference: an editor that understands `$schema` (Visual Studio, VS Code) shows the
description of every field and underlines a mistake while you type. Every file also has unit tests that fail when
the file is wrong or when two files that belong together disagree, so run the CPFlight unit tests after any change.

## The device file

Which message of the panel belongs to which entry (`K021` to `Keys`, `L0121` to `Outputs`), and how a command such as
`L2196` is made from an entry, is explained in
[adding-a-device.md](adding-a-device.md#how-the-panels-messages-map-to-the-file).

`device.<name>.json` says what a model has: its keys, LEDs, display windows, the connections it supports and,
optionally, the finished values it sends, such as a frequency. It is the one place to describe the hardware. A page for each model
([mcp737el.md](mcp737el.md), [mcp737ng.md](mcp737ng.md), [mcp737pro.md](mcp737pro.md), and a page for every chained module, see [the table](config-file.md#modules-with-a-device-file)) is generated from it, and a test
fails when the page is out of date. Follow [adding-a-device.md](adding-a-device.md).

### What a window needs for the guided test

A display entry can carry four optional fields. They are data for the guided output test and the capture checklist
(see [capture.md](capture.md)); a config does not use them.

| Field | Meaning |
|---|---|
| `TestValues` | The values the output test shows in the window, in this order, for example `["1800", "-5800"]`. Each must be a value the window can show (the loader checks it). A window without `TestValues` is not part of the output test. |
| `StartValue` | The value written to the window when its knob step of the checklist starts, so the window shows something to turn. |
| `BeforeTest` | Outputs of the same file, set in this order before the window is tested or its knob is captured: `[{"Output": "V/S WINDOW", "State": 1}, {"Output": "V/S", "State": 1}]`. State 1 is on or shown, 0 is off or blank. |
| `AfterTest` | Outputs set in this order when the window's test or knob step is over: `[{"Output": "V/S", "State": 0}, {"Output": "V/S WINDOW", "State": 0}]`. Leave it out to leave the window as the test left it. |

The EL's V/S window stays blank until its window output (`V/S WINDOW`, the `X1105` command) is on; the V/S LED controls
the same window, and the last command wins. So the V/S entry switches both on before the test and both off after it,
which also leaves the window blank, as the firmware has it after a reset. The speed window needs its output on and has
no `AfterTest`, because it is on by default. The panel can drop a command that follows another too closely, so every
output of these lists is sent twice, 300 ms apart, and one list entry follows the next after that time. The loader
reports an output a list names that the file does not declare, a value the window cannot show, a state other than 0 or 1, and a state the output has no command for.
Describe the dependency in the entry's `Description` too, because the generated page shows that text.

The device file may also carry a `$comment` line (the shipped files point to the docs there); the loader ignores it. That
field is allowed only at the top, not inside an entry; an entry has a `Description` for that.

The program also accepts `// one line` and `/* several lines */` comments in the device files and the configuration file, for example around
an entry you want to switch off for a while. Standard JSON has no comments, so an editor may underline them and another program may refuse
the file. The shipped files therefore only use `$comment`.

### What the joystick definition needs

These fields hold what the MobiFlight joystick definition says and the rest of the device file does not.

| Field | Where | Meaning |
|---|---|---|
| `Joystick` | top level, optional | `InstanceName` (`CPFlight ` and the model name; a module may add a space and more, such as `{Name}`), `VendorId`, `ProductId` (as `0x0403`) and the optional `Mode`: `use` (default) or `override`, see [Mode](#a-joystick-file-on-disk). Leave the block out for a module that is not offered as a joystick. |
| `Button` | key | The number of the button. Not allowed on a `SwitchOff` key, because a switch is one button. |
| `GroupLabel` | switch or position key | The name of the switch (`FD CAPT`) or selector (`ND MODE`), the same on all its positions. It is the label of a switch's button; a selector position is labelled with it and its own label (`ND MODE MAP`). |
| `Label` | output | The label when it differs from the output's `Id`. |
| `AxisId` | encoder | The axis id of the knob, 48 to 55, used once. |
| `DecreaseButton`, `IncreaseButton` | encoder of the `Kind` `Relative` | The buttons for a step down and up. Their labels are the label of the knob with ` DEC` and ` INC`. |
| `Format` | display | How a value is written to the window, with its limits; the number of characters follows from it. See [adding-a-device.md](adding-a-device.md#how-a-window-shows-a-value). |

The fields are described in [adding-a-device.md](adding-a-device.md#how-the-panels-messages-map-to-the-file).

### The Ethernet CDU

`device.cdu737pro.json` has sections of its own for the screen, the lamps, the sides and the text around each message, and takes its
keys from `device.cdu.json`. [adding-a-device.md](adding-a-device.md#a-cdu-with-a-screen) lists them. A change to a key in
`device.cdu.json` therefore changes both CDUs, and both pages have to be generated again. Its joystick definition exists once per side
(`CPFlight CDU737PRO CAPT` and `CPFlight CDU737PRO F/O`), with the lamps as outputs.

## The MobiFlight joystick definition

MobiFlight needs a joystick definition to show a controller in its lists: which inputs and outputs exist, with their
labels. For a CPFlight panel the program builds it from the device file at every start and keeps it in memory; no file is
written. An edit of the device file therefore takes effect at the next start, and there is no second file to keep in
step. A unit test compares the result with the definitions that were written by hand before
(`tests/MobiFlightUnitTests/assets/CpFlight`); change the saved copy too when a definition changes on purpose.

### A joystick file on disk

Someone may still put a `*.joystick.json` with the same `InstanceName` anywhere below the `Joysticks` folder. The `Mode`
of the device file's `Joystick` block decides which one counts:

| `Mode` | What happens |
|---|---|
| `use` (default) | The file on disk goes first, and the log names it. Edits of the device file then no longer change the inputs, outputs and labels MobiFlight shows. |
| `override` | The generated definition goes first. The log warns and names the file that is ignored. |

**After an update from a version that shipped `cpflight_mcp737*.joystick.json`**, delete those files from
`Joysticks/cpflight` if they are still there: with `use` they go before the device file.

### Writing the definitions to files

`CpFlightJoystickDefinitionWriter.cs` can write the generated definitions as `*.joystick.json` files, for the day all
CPFlight devices and what they can do are known. **All its code is commented out, so it never runs.** The top of that
file says how to switch it on. Write to a folder outside `Joysticks`, check the files, and only then copy them:
with `use`, a file in `Joysticks` goes before the device file.

### What a definition holds

A generated definition has this form, and so has a file someone writes by hand. It follows MobiFlight's own
`mfjoystick.schema.json`:

```json
{
  "$schema": "../mfjoystick.schema.json",
  "InstanceName": "CPFlight MCP737EL",
  "VendorId": "0x0403",
  "ProductId": "0x6001",
  "Inputs": [
    { "Id": 10, "Type": "Button", "Label": "SPD INTV" },
    { "Id": 48, "Type": "Axis", "Label": "COURSE CAPT" }
  ],
  "Outputs": [
    { "Id": "N1", "Label": "N1", "Byte": 7 },
    { "Id": "LCD SPEED", "Type": "LcdDisplay", "Label": "IAS/MACH", "Byte": 2, "Cols": 4, "Lines": 1 }
  ]
}
```

| Field | What it holds |
|---|---|
| `InstanceName` | `CPFlight ` followed by the model name of the device file (`CPFlight MCP737PRO`). The program finds the definition by this text. |
| `VendorId`, `ProductId` | The FTDI USB serial chip (`0x0403`, `0x6001`) of the MCP737 panels. MobiFlight needs them because the file has outputs. A CPFlight panel is never matched to a DirectInput or HID device, whatever these say. |
| `Inputs`, type `Button` | One for every momentary key of the device file and one for every switch (the OFF key is the release of the same button) every position of a selector, and the two directions of a relative encoder. `Id` is the `Button` of the key. |
| `Inputs`, type `Axis` | One for every entry of `Encoders`. The panel code finds the `V` message of an axis by its `AxisId` in the device file, so any free id will do; the MCP737 files use 48 to 53 for V01 to V06 and 54 for the bank angle selector (`V09`). An axis id that only a hand-written joystick file names never reports a value, and the log says so. Saved configs refer to an axis by a name made from its id, so do not change the `AxisId` of a panel in use. MobiFlight accepts the axis ids 48 to 55 only; anything else stops MobiFlight from starting. |
| `Outputs` | One for every output of the device file (`Id` is the output id) and one `LcdDisplay` for every display window (`Id` is the display id; `Cols` follows from the `Format`: 3 for the course and heading windows, 4 for speed and 5 for altitude and V/S). `Byte` is numbered by the program: the windows first, then the outputs. It only has to be unique, because a CPFlight panel is never sent bytes. |

The labels are what a user sees in the config wizard, so write them the way the panel is labelled.

## The configuration file

`cpflight.config.json` groups the models into families for the dialog, links each model to its device file, holds the
connection defaults of each model and the table of module ids. See [config-file.md](config-file.md).

## Which file to change for what

| You want to... | Change |
|---|---|
| Fix a key label, a description or an LED command | the device file, then regenerate its page |
| Add a key, an LED or a window | the device file, the generated page |
| Support a new model | a device file with a `Joystick` block, a page, the entry in the configuration file, and the model name in the `DataRow` lists of the tests |
| Change the address or port the dialog suggests | the configuration file |
| Change the baud rate of a model | the configuration file |
| Add a module id that a panel chain reports | `Modules` in the configuration file |
| Change a value the output test shows, or what a window needs switched on or off | `TestValues`, `StartValue`, `BeforeTest` and `AfterTest` of its display in the device file (no code) |
| Change the frequency or code the guided checklist asks for | `TestValues` of the entry in `Values` of the device file (no code) |
| Change how many clicks or seconds the guided checklist asks for | `Checklist` in the configuration file (no code) |
| Make a value from a radio panel available | the `Values` section of the device file |
