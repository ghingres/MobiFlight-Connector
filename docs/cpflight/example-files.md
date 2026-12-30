# The example files

For every CPFlight device whose commands we know there is a file that ends in `.example`, next to the real files in
`Joysticks/cpflight`. The program skips them, because their names do not end in `.json`. They are there to copy from and
to try out a module that has no file yet.

`cpflight.config.json.example` is the whole configuration file, with all of them linked in its `Modules` table.

**The files marked "example only" are written from CPFlight's documents. Nobody has tried them on a real panel.** The unit tests
only prove that the program accepts them.

| Example | Modules | Status | What is in it | Not possible yet |
|---|---|---|---|---|
| `device.mcp737el`, `device.mcp737ng`, `device.mcp737pro` | the MCP itself | in use | everything | |
| `device.efis` | EFI1, EFI2 | in use | everything | |
| `device.nav` | NAV1, NAV2 | in use | frequency, TEST | |
| `device.com` | COM1, COM2 | in use | frequency, TEST | |
| `device.adf` | ADF1, ADF2 | example only | ADF/ANT switch | the frequency (two messages), the on/off switch |
| `device.atc` | XPND | example only | mode, XPNDR and ALT SOURCE selectors, TEST, IDENT, FAIL LED | the transponder code |
| `device.multi` | M_VHF1, M_VHF2 | example only | keys, LED, tuning step, VHF 1 and VHF 2 frequencies | HF SENS knob, VHF 3 and HF frequencies |
| `device.mmnav` | M_NAV1, M_NAV2 | example only | keys | the two frequency windows |
| `device.asp` | ASP1, ASP2 | example only | microphone keys and LEDs, switches | the volume knobs |
| `device.wxr` | WXR2 | example only | keys, AUTO and L/R switches | tilt and gain knobs |
| `device.radar` | RADAR | example only | mode selector, key, LEDs | tilt and gain knobs |
| `device.cdu` | CDU1, CDU2 | example only | keys, LEDs | the screen (not in the documents) |
| `device.mip` | MIP1 | example only | buttons, selectors, N1, speed and ISFD knobs, LEDs (state 2 blinks) | brightness knobs, nose wheel |
| `device.fire` | FIRE | example only | everything in the list | |
| `device.cargo` | CARGO | example only | everything in the list | |

There is no example for TRIM, which only shows two values in a form the program cannot write yet, nor for BRT2 and BRTINT1,
for which we have no command list.

The `$comment` at the top of each example says what is missing and where CPFlight's list looks wrong.

## Trying an example

1. Close MobiFlight and make a copy of `cpflight.config.json`.
2. Copy the example to the same name without `.example`: `device.atc.json.example` becomes `device.atc.json`.
3. In `cpflight.config.json`, find the module (`XPND`) and add the `Device` and `Placeholders` lines from
   `cpflight.config.json.example`. Add only the modules whose file you copied: a link to a file that is not there is
   reported as a problem.
4. Start MobiFlight. The module appears as a controller of its own a few seconds after the panel. If it does not, look in the
   log for a CPFlight problem line.
5. Make a traffic capture (see [capture.md](capture.md)) while you press each key once. That shows whether the commands in the
   file are right.

An update of MobiFlight can replace `cpflight.config.json`, so keep your changed copy.

## Comments in the files

The program accepts `// one line` and `/* several lines */` comments in the device files and the configuration file, also around an entry you want to
switch off for a while. Standard JSON has no comments, so an editor may underline them and another program may refuse the
file. The shipped files therefore use a `$comment` field at the top. That field is allowed only there, not inside an entry; an
entry has a `Description` for that.

## Keeping them right

- When a real file changes, change its example in the same way; only the `$comment` may differ.
- When an example becomes a real file, copy it without `.example` and move its link to `cpflight.config.json`.
- The unit tests (`ExampleFilesTests`) load all examples together and compare them with the real files.
