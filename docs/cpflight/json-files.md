# The JSON files of the CPFlight support

Everything that differs between CPFlight models is data, not code. Four kinds of file live in
`src/MobiFlightConnector/Joysticks/cpflight` (installed in the `Joysticks` folder next to the program). This page says
what each is for and which instructions to follow when you change it.

| File | One per | Read by | Instructions |
|---|---|---|---|
| `<model>.cpflight.json` (for example `mcp737el.cpflight.json`) | model | The CPFlight code | [adding-a-device.md](adding-a-device.md) |
| `cpflight-device.schema.json` | project | The loader, to check every device file | the same page |
| `cpflight_<model>.joystick.json` | model | MobiFlight | [below](#the-mobiflight-joystick-definition) |
| `cpflight-families.json` and `cpflight-families.schema.json` | project | The CPFlight code | [family-catalogue.md](family-catalogue.md) |

The `mod485.json` file that maps chained modules to device files does not exist yet. It arrives with the support for
chained devices and gets its own instructions then.

The schemas are the exact reference: an editor that understands `$schema` (Visual Studio, VS Code) shows the
description of every field and underlines a mistake while you type. Every file also has unit tests that fail when
the file is wrong or when two files that belong together disagree, so run the CPFlight unit tests after any change.

## The device file

`<model>.cpflight.json` says what a model has: its keys, LEDs, display windows, the connections it supports and,
optionally, named values at offsets. It is the one place to describe the hardware. A page for each model
([mcp737el.md](mcp737el.md), [mcp737ng.md](mcp737ng.md), [mcp737pro.md](mcp737pro.md)) is generated from it, and a test
fails when the page is out of date. Follow [adding-a-device.md](adding-a-device.md).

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

## The family catalogue

`cpflight-families.json` groups the models into families for the dialog and holds the connection defaults of each
model. See [family-catalogue.md](family-catalogue.md).

## Which file to change for what

| You want to... | Change |
|---|---|
| Fix a key label, a description or an LED command | the device file, then regenerate its page |
| Add a key, an LED or a window | the device file, the joystick definition, the generated page |
| Support a new model | a device file, a joystick definition, a page, the catalogue entry, and the model name in the `DataRow` lists of the tests |
| Change the address or port the dialog suggests | the catalogue |
| Change the baud rate of a model | the catalogue |
| Make a value from a radio panel available | the `Values` section of the device file |
