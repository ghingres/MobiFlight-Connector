# The JSON files of the CPFlight support

Everything that differs between CPFlight models is data, not code. Five kinds of file live in
`src/MobiFlightConnector/Joysticks/cpflight` (installed in the `Joysticks` folder next to the program). This page says
what each is for and which instructions to follow when you change it.

These pages ship with the program: the build copies them to `Joysticks/cpflight/docs`, next to the files they describe,
and `Joysticks/cpflight/README.md` says where to start. The pages in the repository (`docs/cpflight`) are the one source.

| File | One per | Read by | Instructions |
|---|---|---|---|
| `cpflight.config.json` and `cpflight-config.schema.json` | project | The CPFlight code | [config-file.md](config-file.md) |
| `device.<name>.json` (for example `device.mcp737el.json`) | model | The CPFlight code | [adding-a-device.md](adding-a-device.md) |
| `cpflight-device.schema.json` | project | The loader, to check every device file | the same page |
| `cpflight_<model>.joystick.json` | model | MobiFlight | [below](#the-mobiflight-joystick-definition) |

`cpflight.config.json` is the entry point: it lists the families and models, links each model to its device file and
holds the table of module ids that a chained panel reports in its `MOD485` message. A device file does not repeat any of
that.

The schema is deliberately not called `device.schema.json`: the loader reads every file that matches `device.*.json` as
a device file.

The schemas are the exact reference: an editor that understands `$schema` (Visual Studio, VS Code) shows the
description of every field and underlines a mistake while you type. Every file also has unit tests that fail when
the file is wrong or when two files that belong together disagree, so run the CPFlight unit tests after any change.

## The device file

`device.<name>.json` says what a model has: its keys, LEDs, display windows, the connections it supports and,
optionally, named values at offsets. It is the one place to describe the hardware. A page for each model
([mcp737el.md](mcp737el.md), [mcp737ng.md](mcp737ng.md), [mcp737pro.md](mcp737pro.md)) is generated from it, and a test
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
reports an output a list names that the file does not declare, a value the window cannot show, and a state other than 0 or 1.
Describe the dependency in the entry's `Description` too, because the generated page shows that text.

The device file may also carry a `$comment` line (the shipped files point to the docs there); the loader ignores it.

## The MobiFlight joystick definition

`cpflight_<model>.joystick.json` is the file MobiFlight reads to show the controller in its lists: which inputs and
outputs exist, with their labels. It follows MobiFlight's own `mfjoystick.schema.json`, like every `*.joystick.json`
file, and has to agree with the device file of the same model. A unit test compares the two and names the difference.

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
    { "Id": "N1", "Label": "N1", "Byte": 21 },
    { "Id": "LCD SPEED", "Type": "LcdDisplay", "Label": "IAS/MACH", "Byte": 2, "Cols": 4, "Lines": 1 }
  ]
}
```

| Field | What to put there |
|---|---|
| `InstanceName` | `CPFlight ` followed by the model name of the device file (`CPFlight MCP737PRO`). The program finds the definition by this text. |
| `VendorId`, `ProductId` | The FTDI USB serial chip (`0x0403`, `0x6001`) of the MCP737 panels. MobiFlight needs them because the file has outputs. A CPFlight panel is never matched to a DirectInput or HID device, whatever these say. |
| `Inputs`, type `Button` | One for every momentary key of the device file (its key id) and one for every switch (the id of the ON key; the OFF key is the same button's release). |
| `Inputs`, type `Axis` | One for every display window, with the id **display index + 47** (V01 is 48 ... V06 is 53), plus 54 for the bank angle selector (reported as `V09`). MobiFlight accepts the axis ids 48 to 55 only; anything else stops MobiFlight from starting. |
| `Outputs` | One for every LED output of the device file (`Id` is the output id, `Byte` its component number) and one `LcdDisplay` for every display window (`Id` is the display id, `Byte` its index; `Cols` is 3 for the course and heading windows, 4 for speed and 5 for altitude and V/S). |

The labels are what a user sees in the config wizard, so write them the way the panel is labelled.

## The configuration file

`cpflight.config.json` groups the models into families for the dialog, links each model to its device file, holds the
connection defaults of each model and the table of module ids. See [config-file.md](config-file.md).

## Which file to change for what

| You want to... | Change |
|---|---|
| Fix a key label, a description or an LED command | the device file, then regenerate its page |
| Add a key, an LED or a window | the device file, the joystick definition, the generated page |
| Support a new model | a device file, a joystick definition, a page, the entry in the configuration file, and the model name in the `DataRow` lists of the tests |
| Change the address or port the dialog suggests | the configuration file |
| Change the baud rate of a model | the configuration file |
| Add a module id that a panel chain reports | `Modules` in the configuration file |
| Change a value the output test shows, or what a window needs switched on or off | `TestValues`, `StartValue`, `BeforeTest` and `AfterTest` of its display in the device file (no code) |
| Make a value from a radio panel available | the `Values` section of the device file |
