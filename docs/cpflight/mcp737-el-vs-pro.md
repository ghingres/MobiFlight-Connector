# MCP737EL compared with the MCP737PRO

The `mcp737el.cpflight.json` device file describes the **MCP737EL** only. The MCP737PRO speaks the same serial
protocol, but two hardware differences change how some messages behave. This page is written by hand; the generated
page for the EL is `mcp737el.md`.

| | MCP737EL (supported) | MCP737PRO (not described yet) |
|---|---|---|
| Auto-throttle switch | Plain toggle switch. It stays where the pilot puts it and does not snap off when the sim disconnects the auto-throttle. | Electromagnetic disengage: the switch physically snaps off when the sim disconnects the auto-throttle. |
| Heading and bank angle | One knob. Hold HDG SEL for about 2 seconds, turn the heading knob to choose the bank limit (10, 15, 20, 25 or 30), press HDG SEL again or wait for it to time out. | Two concentric knobs: the outer ring sets the bank angle limit, the inner knob sets the heading. |

## What this means for the adapter

- **A/T switch input.** `K019` (arm) and `K020` (off) behave the same on both models.
- **A/T DISENGAGE output.** It sends `L0097`. CPFlight's command list says this means "A/T light blinking" on the EL,
  USB and RS232 versions and "A/T disconnect" on the PRO. On the EL it only blinks the light; nothing moves.
- **Bank angle input.** The panel reports the limit as `V09nn` (read-only, 10 to 30 in steps of 5). It is exposed as
  the BANK ANGLE axis. The PRO is expected to send the same message from its outer ring, but that has not been checked.
- **HDG SEL hold on the EL.** A momentary key is reported when it is released, so the 2-second hold and the press
  that confirms the bank limit are reported as HDG SEL presses, like any other press. The panel gives the host no way
  to tell a long press from a short one. A config can ignore HDG SEL while the bank angle value has just changed.

## Adding the PRO

Add a second `*.cpflight.json` file with its own model name (see `adding-a-device.md`). Check the PRO's model string
first, because the adapter looks a device up by the model name the panel reports. The PRO also needs its own tests.
