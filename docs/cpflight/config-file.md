# The CPFlight configuration file

`cpflight.config.json` sits next to the device files (`src/MobiFlightConnector/Joysticks/cpflight`, installed in the
`Joysticks` folder). It does three things the device files do not:

- It groups the models into **families**, which is how the CPFlight dialog offers them (family, then model, then
  connection type), and links each model to its **device file**.
- It holds the **connection defaults** of each model: the baud rate of the USB connection, and the address and port the
  dialog suggests for a TCP/IP connection.
- It holds the **module table**: every module id a panel chain can report in its `MOD485` message, so the program can
  read that message without any code that knows the ids.

A device file still says what a model can do and which connections it supports (`Connections`). The configuration only
says how to find and start it. `cpflight-config.schema.json` checks the shape of the file; the program checks the rules
between entries. A configuration that cannot be read is logged as a warning: the models are listed without a family and
every module id in a `MOD485` message counts as unknown, so a damaged file never takes the dialog away.

## Layout

```json
{
  "DefaultModel": "MCP737EL",
  "Checklist": { "KnobClicks": 3, "HoldSeconds": 2 },
  "Families": [
    {
      "Id": "MCP",
      "Label": "Mode control panel (MCP)",
      "Protocol": "mcp-ascii",
      "Models": [
        { "Model": "MCP737EL", "Device": "device.mcp737el.json", "BaudRate": 38400 },
        { "Model": "MCP737PRO", "Device": "device.mcp737pro.json", "BaudRate": 38400, "TcpDefaults": { "Host": "192.168.1.40", "Port": 4500 } }
      ]
    }
  ],
  "Modules": [
    { "Id": "EFI1", "Description": "EFIS control panel 1 (captain)" },
    { "Id": "M_NAV1", "Description": "NAV radio panel 1, upgraded version (replaces NAV1)" }
  ]
}
```

| Field | Meaning |
|---|---|
| `DefaultModel` | Optional. The model the dialog starts with for a new panel, and the model of a stored panel that names none. It must be a `Model` listed below. Default: the first model in the file. |
| `Checklist` | Optional. The numbers in the instructions of the guided checklist (see [capture.md](capture.md)): `KnobClicks`, the slow clicks each way for a knob without end stops (1 to 20, default 3), and `HoldSeconds`, how long a button that also reports its release is held (1 to 10, default 2). |
| `Id` | Short unique name of the family: letters, digits, `_` or `-`, up to 16 characters. |
| `Label` | The name shown in the picker. |
| `Protocol` | The wire protocol of every model in the family. `mcp-ascii` is the only one the program knows: the text protocol of the MCP737 panels. A new protocol needs code behind it, so the schema lists the keys that exist. |
| `Models[].Model` | The model name, equal to the `Model` of its device file. |
| `Models[].Device` | The file name of the model's device file, for example `device.mcp737el.json`. Optional in the schema, but the shipped entries all have it, and a unit test checks that the file exists and describes that model. Two models cannot share a file. |
| `Models[].BaudRate` | Optional. The baud rate of the USB connection. Default 38400. |
| `Models[].TcpDefaults.Host` | Optional. The address the device has out of the box. Leave it out when the device uses DHCP. |
| `Models[].TcpDefaults.Port` | The TCP port. Required when `TcpDefaults` is present. |
| `Models[].Description` | Optional note for people reading the file. |

| `Modules[].Id` | A module id exactly as the panel chain writes it in `MOD485`, for example `EFI1` or `M_NAV1`: letters, digits and `_`, up to 16 characters. Unique. |
| `Modules[].Description` | A short readable description. Not used by the protocol. |
| `Modules[].Device` | Optional. The device file of the module, for example `device.efis.json`. Several modules can link the same file, but not the file of a model. Leave it out while no file describes the module; the program then only logs that the module is there. |
| `Modules[].Placeholders` | Optional, only with `Device`. What the `{Name}` marks of the device file stand for in this module; see [below](#one-file-for-several-modules). |
| `Modules[].DetectByMessage` | Optional, only with `Device`. A module that `MOD485` does not list is still added when a message arrives that only its device file has. `false` switches that off, for a module that shares a message with another one: COM1 and the multi radio M_VHF1 send the same frequency message. Default `true`. |

Defaults are suggestions only: the user can change the address and the port. Do not enter a value that has not been
checked against the vendor's manual or a capture; leave the field out instead.

## The module table

A panel chain names its modules in one line without separators: `MOD485EFI1EFI2NAV1M_NAV1`. The ids differ in length
(`EFI1` has four characters, `BRTINT1` seven), so the program needs the table to tell where one id ends. When two ids
start the same way it tries the longer one first. An id that is not in the table is logged as unknown and ignored, and
the rest of the line is still read.

An id that starts with `M_` is the **upgraded** version of the module with the same name without the prefix
(`M_NAV1` replaces `NAV1`). Both are known; when a chain reports both, the upgraded one is used and the log says so.
That `M_` rule is the only part of the module table that is code.

To add a module id, add one entry to `Modules`. Ids that CPFlight's TestCPflightHardware program rejected (`WXR_`,
`WXR1`, `VHF1`, `VHF2`, `DME1`, `DME2`) are deliberately not listed. Do not enter an id that has not been seen in a real
`MOD485` line or a vendor document.

### One file for several modules

The two EFIS panels send the same commands except for one digit. One device file describes both, with a mark where they
differ, and each module says what the mark stands for:

```json
{ "Id": "EFI1", "Device": "device.efis.json", "Placeholders": { "Side": "0", "Name": "CAPT" } },
{ "Id": "EFI2", "Device": "device.efis.json", "Placeholders": { "Side": "1", "Name": "F/O" } }
```

`"Command": "B0{Side}1"` in the file is then `B001` for the captain and `B011` for the first officer. The marks are filled
in when the file is loaded, before it is checked. A mark without a value and a value that the file does not use are both
errors. Every module becomes a MobiFlight controller of its own, so its `InstanceName` needs a mark too
(`CPFlight EFIS737 {Name}`), and two modules can use the same button numbers.

### Several files for one module

MobiFlight allows 8 axes per controller, and the audio panel has 14 volume knobs. `MoreDevices` names further device files of the
same module, and each file becomes a controller:

```json
{ "Id": "ASP1", "Device": "device.asp.json", "MoreDevices": [ "device.aspnav.json" ], "Placeholders": { "Name": "ASP1", "Unit": "1" } }
```

All files get the same `Placeholders`, so each has to use every mark. The serial of the first controller ends in `-ASP1`, that of the
second in `-ASP1-2`. Saved configs find a controller by its serial, so add a file only at the end of the list. When the panel does not
list the module, a message of one file connects all its controllers.

### Modules with a device file

These files are written from CPFlight's documents. **None of them has been tested on a real panel in MobiFlight yet.** The page
of a module is generated from its file.

| Modules | Panel | Device file | Page |
|---|---|---|---|
| EFI1, EFI2 | EFIS | `device.efis.json` | [efis737.md](efis737.md) |
| NAV1, NAV2 | NAV radio | `device.nav.json` | [nav737.md](nav737.md) |
| COM1, COM2 | COM radio | `device.com.json` | [com737.md](com737.md) |
| ADF1, ADF2 | ADF radio | `device.adf.json` | [adf737.md](adf737.md) |
| XPND | transponder | `device.atc.json` | [atc737.md](atc737.md) |
| WXR2 | weather radar | `device.wxr.json` | [wxr737.md](wxr737.md) |
| RADAR | weather radar, older version | `device.radar.json` | [radar737.md](radar737.md) |
| ASP1, ASP2 | audio panel, two controllers | `device.asp.json`, `device.aspnav.json` | [asp737.md](asp737.md), [aspnav737.md](aspnav737.md) |
| CDU1, CDU2 | control display unit: keys and LEDs, not the screen | `device.cdu.json` | [cdu737.md](cdu737.md) |
| (no module) | CDU737PRO, the Ethernet CDU: a model of its own with keys, lamps and screen | `device.cdu737pro.json` | [cdu737pro.md](cdu737pro.md) |
| MIP1 | main instrument panel | `device.mip.json` | [mip737.md](mip737.md) |
| M_VHF1, M_VHF2 | multi radio, two controllers | `device.multi.json`, `device.multihf.json` | [multi737.md](multi737.md), [multihf737.md](multihf737.md) |
| M_NAV1, M_NAV2 | multi-mode NAV radio | `device.mmnav.json` | [mmnav737.md](mmnav737.md) |
| TRIM | trim panel, windows only | `device.trim.json` | [trim737.md](trim737.md) |
| FIRE | fire panel | `device.fire.json` | [fire737.md](fire737.md) |
| CARGO | cargo fire panel | `device.cargo.json` | [cargo737.md](cargo737.md) |

BRT2 and BRTINT1 have no file, because we have no command list for them.

## Rules

- Family ids are unique, and a model is listed in one family only.
- Every model of the configuration should have a `device.<name>.json` file, and the `Device` entry names it. A device
  file that the configuration does not list still works: it is offered without a family, and one Info line says so in
  the log.
- Module ids are unique.
- The `Protocol` of a family is `mcp-ascii` (the panels, `Q001` and so on) or `cdu-ascii` (the Ethernet CDU). It has to fit the
  device file: a file with a `Screen` is a CDU. A unit test checks that.
- `TcpDefaults` belongs to models whose device file allows the `Tcp` connection. A unit test checks that the shipped files
  agree.

## Adding a model

1. Write the device file (see `adding-a-device.md`).
2. List the model under its family here, with its device file, its baud rate and, for an Ethernet model, its TCP defaults.
3. Run the CPFlight unit tests. They fail when a device file is missing from the catalogue.
