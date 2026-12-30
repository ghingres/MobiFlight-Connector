# CPFlight device files

This folder holds the files that describe the CPFlight panels MobiFlight supports. They are plain JSON files, so a
panel can be changed or added without changing the program.

| File | What it is |
|---|---|
| `cpflight.config.json` and `cpflight-config.schema.json` | The **configuration file**: the families and models, the device file of each model, the connection defaults the dialog suggests, and the table of module ids a panel chain reports. Start here. |
| `device.mcp737el.json`, `device.mcp737ng.json`, `device.mcp737pro.json` | The **device files**: the keys, LEDs and display windows of one model, plus what the guided test needs (test values, what to switch on before a window is tested and off after it). |
| `device.efis.json` | The device file of a chained **module**: the EFIS panels. One file for both sides; the `Modules` table of the configuration file fills in the differences. |
| `device.nav.json`, `device.com.json`, `device.adf.json` | The device files of the radio panels NAV1 and NAV2, COM1 and COM2, and ADF1 and ADF2, used the same way. |
| `device.atc.json`, `device.wxr.json` | The device files of the transponder panel (XPND) and the weather radar panel (WXR2). |
| `device.asp.json`, `device.aspnav.json` | The device files of the audio panels ASP1 and ASP2, which are two controllers each. |
| `*.json.example` | **Examples**: one for every chained module that has no real file yet but whose commands are known, and the configuration file that links them. The program does not load them, because their names do not end in `.json`. `docs/example-files.md` lists them and says how to try one. |
| `cpflight-device.schema.json` | The rules a device file must follow. An editor such as Visual Studio uses it (through the `$schema` line) to check the file and to show what each field means. |

MobiFlight's joystick definition of a panel (its inputs and outputs in a config) is generated from the device file at every
start, so no `*.joystick.json` file is needed here. If an older version left `cpflight_mcp737*.joystick.json` files in this
folder, delete them: they would go before the device files. `docs/json-files.md` explains this.

## Where the instructions are

The maintenance instructions are in the `docs` folder next to this file:

- `docs/json-files.md`: every JSON file, field by field, and which file to change for what.
- `docs/config-file.md`: the configuration file: families, device links, connection defaults and module ids.
- `docs/adding-a-device.md`: step by step, how to add or change a device, and how the panel's messages (`K021`,
  `L0121`, `V03`) map to the entries of the file.
- `docs/mcp737el.md`, `docs/mcp737ng.md`, `docs/mcp737pro.md`: a reference page per model, generated from its device file (`docs/efis737.md` for the captain's EFIS, `docs/nav737.md` for NAV1, `docs/com737.md` for COM1, `docs/adf737.md` for ADF1, `docs/atc737.md` for the transponder, `docs/wxr737.md` for the weather radar, `docs/asp737.md` and `docs/aspnav737.md` for ASP1).
- `docs/example-files.md`: the example files: what each one covers, what is missing and how to try one.
- `docs/capture.md`: the traffic capture, the guided checklist and the output test that these files drive.

The same pages are in the project repository under `docs/cpflight`.

## The two rules

1. After you change a device file, check it loads: start MobiFlight and look in the log for a CPFlight problem line. A file
   with a mistake is skipped, and the log names the file, the entry and the reason.
2. The reference pages in the repository (`docs/cpflight/mcp737*.md`) are generated from the device files and a test fails
   when a page is out of date, so a change to a device file in the repository needs its page regenerated.
