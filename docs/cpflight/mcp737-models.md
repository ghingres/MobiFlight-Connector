# The MCP737 models: EL, NG and PRO

MobiFlight supports three CPFlight MCP737 mode control panels. Each has a device file in `Joysticks/cpflight/`
(`device.mcp737el.json`, `device.mcp737ng.json`, `device.mcp737pro.json`) and a generated
reference page ([mcp737el.md](mcp737el.md), [mcp737ng.md](mcp737ng.md), [mcp737pro.md](mcp737pro.md)). The three
files list the same keys, LEDs and windows, because the models speak the same commands. They differ in the notes,
and in how the panel can be connected.

| | MCP737EL | MCP737NG (NG, NG-MAX) | MCP737PRO (PRO, PRO2, PRO3) |
|---|---|---|---|
| Model name on the wire | `MCP737EL` (seen, firmware 116) | `MCP737NG` (seen in CPFlight's own startup example, firmware 105; not seen on hardware here) | `MCP737PRO` (seen, firmware 117) |
| Connection offered in the dialog | USB serial | USB serial | USB serial or TCP/IP |
| A/T ARM switch | Plain toggle: stays where the pilot puts it | Electromagnetic disengage (CPFlight's NG-MAX page) | Electromagnetic disengage (CPFlight's PRO3 page) |
| A/T DISENGAGE output (`L0097`) | Only makes the A/T light blink | Expected to snap the switch off; not checked | Snaps the switch off |
| Bank angle limit | Hold HDG SEL about 2 s, turn the heading knob (reports `V09`) | "Bank selector"; type not stated | Outer ring of two concentric knobs (`V09` appears in the startup dump) |
| Chain of other modules | none | 5-pole DIN socket | Central unit for EFIS, MIPs, radios |
| Tested on hardware | Yes | No | Startup capture only |

## Where the facts come from

- **EL:** tested here, firmware 116. See `mcp737el.md` and the protocol notes in the project.
- **NG:** [CPFlight's MCP737NG-MAX page](https://cpflight.com/en/prodotto/mcp737ng-max/) lists USB, a 5-pole DIN
  socket and "Auto Throttle with electromagnetic disengage". Its download list includes `Inst_PMDG737NG_105`, which
  matches the `CPMCP737NG105` identification line in CPFlight's serial documentation. Nothing about the NG has been
  captured from a real panel, so the NG file is the EL file with descriptions taken from that page.
- **PRO:** [CPFlight's MCP737PRO3 page](https://cpflight.com/en/prodotto/mcp737pro3/) lists "Ethernet connection with
  TCPIP communication protocol", electromagnetic A/T disengagement and "dual concentric knobs". A startup capture of
  a USB MCP737PRO (firmware 117) shows the same handshake as the EL, with the chained modules listed after MOD485.
  CPFlight's SDK says the MCP737PRO2 and PRO3 communicate by TCP/IP.

## Connection rules

The model decides what the dialog offers. This is the `Connections` entry of the device file: `["Serial"]` for the EL
and NG, `["Serial", "Tcp"]` for the PRO. A file without the entry means USB only. The backend refuses a list where a
model has a connection it does not support.

TCP/IP connections are experimental, see [tcp-connection.md](tcp-connection.md). MobiFlight writes a line to the log
at start-up for each enabled panel it did not connect, with the reason.

## What a panel that reports another model does

The model you pick in the dialog selects the device file, the MobiFlight definition and the controller name
(`JS-CPFLIGHT-<MODEL>-<name>`). If the panel then reports a different model, MobiFlight logs one warning that names both,
and the panel keeps working as the model you picked, because the controller cannot change while MobiFlight runs.
Pick the matching model in the dialog to remove the warning. A model name that has no device file (for example a
PRO3 that reports something other than `MCP737PRO`) is logged with its exact name. Please report such a name.

## Not supported yet

The chained modules (EFIS, radios, ATC, audio panel, weather radar, CDU) send their messages through the MCP. The **EFIS**
panels have a device file and become controllers of their own (`CPFlight EFIS737 CAPT` and `CPFlight EFIS737 F/O`); see
[efis737.md](efis737.md). The radio panels **NAV1**, **NAV2**, **COM1**, **COM2**, **ADF1** and **ADF2** have one as well (`CPFlight NAV737 NAV1`,
`CPFlight COM737 COM1`, `CPFlight ADF737 ADF1`; see [nav737.md](nav737.md), [com737.md](com737.md) and [adf737.md](adf737.md)), but not the upgraded versions (M_NAV1, M_NAV2,
M_VHF1, M_VHF2). So has the **transponder** (`CPFlight ATC737`, see [atc737.md](atc737.md)) and the **weather radar** (`CPFlight WXR737`, see [wxr737.md](wxr737.md)). The **audio panel** is two controllers, `CPFlight ASP737 ASP1` and `CPFlight ASP737 ASP1 NAV` (see [asp737.md](asp737.md) and [aspnav737.md](aspnav737.md)). These files are written from CPFlight's documents and not yet checked on a panel. Of the other modules the
program only logs that the panel reports them, but most have an example file to try, see [example-files.md](example-files.md).
The modules use separate message families (`S`, `M`, `Z`,
`ASP…`, `WXR_…`, `V10` to `V13`), so they do not collide with the MCP keys (`K010` to `K041`, `K121`).
