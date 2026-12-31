using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Writes the human-readable reference for a device description: which keys, LEDs and windows the panel has and
    /// what the host sends for each state. The text is generated from the same data the adapter runs on, so it cannot
    /// disagree with the code. Lines end with a line feed so the output is identical on every platform.
    /// </summary>
    public static class CpFlightDeviceDocumentation
    {
        /// <summary>Builds the reference as Markdown.</summary>
        public static string ToMarkdown(CpFlightDeviceDescription device)
        {
            ArgumentNullException.ThrowIfNull(device);

            var text = new StringBuilder();
            var sourceFileName = string.IsNullOrEmpty(device.SourceName) ? "the device description file" : Path.GetFileName(device.SourceName);

            text.Append("# ").Append(device.Label).Append('\n');
            text.Append('\n');
            text.Append("Model name reported by the panel: `").Append(device.Model).Append("`.\n");
            text.Append("Generated from `").Append(sourceFileName).Append("`. Do not edit this page; edit the JSON file and generate it again.\n");

            AppendKeys(text, device);
            AppendOutputs(text, device);
            AppendEncoders(text, device);
            AppendRelativeEncoders(text, device);
            AppendPositionKnobs(text, device);
            AppendDisplays(text, device);

            AppendValues(text, device);

            AppendCdu(text, device.Cdu);

            return text.ToString();
        }

        // The second file of a module can have knobs only.
        private static void AppendKeys(StringBuilder text, CpFlightDeviceDescription device)
        {
            if (device.Keys.Count == 0) return;

            text.Append("\n## Keys\n\n");
            text.Append("Commands the panel sends. A momentary key is reported when it is released. ");
            text.Append("A two-position switch has one command for each position; both belong to the same switch, which is one button in MobiFlight: ");
            text.Append("on is a press, off is the release.");
            if (device.Keys.Any(key => key.Kind == CpFlightKeyKind.Position))
            {
                text.Append(" Every position of a selector is a button of its own, which stays pressed while the selector stands on it.");
            }

            text.Append("\n\n");
            text.Append("| Command | Button | Label | Kind | Switch | Notes |\n");
            text.Append("|---|---|---|---|---|---|\n");
            foreach (var key in device.Keys)
            {
                text.Append("| ").Append(Cell(DescribeCommand(key))).Append(" | ").Append(key.Button?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(" | ")
                    .Append(Cell(key.Label)).Append(" | ").Append(key.Kind).Append(" | ").Append(Cell(key.GroupLabel)).Append(" | ")
                    .Append(Cell(key.Description)).Append(" |\n");
            }
        }

        // The Values section only appears for a device whose file declares values, so the pages of the MCP737 models stay as they are.
        private static void AppendValues(StringBuilder text, CpFlightDeviceDescription device)
        {
            if (device.Values.Count == 0) return;

            text.Append("\n## Values\n\n");
            text.Append("Finished values the panel sends in one go: the command followed by the number. The axis gives the value. ");
            text.Append("A value with limits can also be written by a config, as a display with the id of the value.\n\n");
            text.Append("| Id | Label | Command | Kind | Axis | Written | Notes |\n");
            text.Append("|---|---|---|---|---|---|---|\n");
            foreach (var value in device.Values)
            {
                var limits = value.Writable
                    ? value.Min.ToString("0.00", CultureInfo.InvariantCulture) + " to " + value.Max.ToString("0.00", CultureInfo.InvariantCulture)
                    : "no";
                text.Append("| ").Append(Cell(value.Id)).Append(" | ").Append(Cell(value.Label)).Append(" | ")
                    .Append(Cell(string.Join(", ", value.Parts.Select(part => part.Command)))).Append(" | ").Append(value.Kind).Append(" | ")
                    .Append(value.AxisId.ToString(CultureInfo.InvariantCulture)).Append(" | ").Append(limits).Append(" | ")
                    .Append(Cell(value.Description)).Append(" |\n");
            }
        }

        // "K021", or "Z00020, release Z00021" for a key that also reports that it is let go.
        private static string DescribeCommand(CpFlightKeyInfo key)
            => key.ReleaseCommand is null ? key.Command : $"{key.Command}, release {key.ReleaseCommand}";

        private static void AppendOutputs(StringBuilder text, CpFlightDeviceDescription device)
        {
            if (device.Outputs.Count == 0) return;

            text.Append("\n## Outputs\n\n");
            text.Append("LEDs and functions the host sets, with the command for each state. \"Repeat\" means the command is sent a second time shortly after, ");
            text.Append("to cover a command the panel missed. \"Clear at stop\" means the output is turned off when the config stops.\n\n");
            text.Append("| Id | State to command | Repeat | Clear at stop | Notes |\n");
            text.Append("|---|---|---|---|---|\n");
            foreach (var output in device.Outputs)
            {
                text.Append("| ").Append(Cell(output.Id)).Append(" | ").Append(Cell(DescribeStates(output))).Append(" | ")
                    .Append(output.VerifyAfterSend ? "yes" : "no").Append(" | ").Append(output.ClearAtStop ? "yes" : "no").Append(" | ")
                    .Append(Cell(output.Description)).Append(" |\n");
            }
        }

        private static void AppendDisplays(StringBuilder text, CpFlightDeviceDescription device)
        {
            if (device.Displays.Count == 0) return;

            text.Append("\n## Displays\n\n");
            var hasTextWindow = device.Displays.Any(display => display.Format?.Kind == CpFlightDisplayFormatKind.Text);
            text.Append(hasTextWindow ? "Text windows." : "Numeric windows.").Append(" The host writes one by sending the command followed by the value.\n\n");
            text.Append("| Command | Id | Label | Notes |\n");
            text.Append("|---|---|---|---|\n");
            foreach (var display in device.Displays)
            {
                text.Append("| ").Append(Cell(display.Command)).Append(" | ").Append(Cell(display.DisplayId)).Append(" | ")
                    .Append(Cell(display.Label)).Append(" | ").Append(Cell(display.Description)).Append(" |\n");
            }
        }

        // Knobs and selectors with the window each one drives: the display that has the same command.
        private static void AppendEncoders(StringBuilder text, CpFlightDeviceDescription device)
        {
            var encoders = device.Encoders.Where(encoder => encoder.Kind == CpFlightEncoderKind.Absolute).ToList();
            if (encoders.Count == 0) return;

            text.Append("\n## Encoders\n\n");
            text.Append("Knobs and selectors that report a number: the panel sends the command followed by the value (not a number of clicks). ");
            text.Append("A knob drives the window that has the same command.\n\n");
            text.Append("| Command | Label | Axis | Window | Notes |\n");
            text.Append("|---|---|---|---|---|\n");
            foreach (var encoder in encoders)
            {
                text.Append("| ").Append(Cell(encoder.Command)).Append(" | ").Append(Cell(encoder.Label)).Append(" | ")
                    .Append(encoder.AxisId.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                    .Append(Cell(device.FindDisplay(encoder.Command)?.DisplayId ?? "none")).Append(" | ")
                    .Append(Cell(encoder.Description)).Append(" |\n");
            }
        }

        // Knobs that report a direction and a step, with the two buttons they press.
        private static void AppendRelativeEncoders(StringBuilder text, CpFlightDeviceDescription device)
        {
            var encoders = device.Encoders.Where(encoder => encoder.Kind == CpFlightEncoderKind.Relative).ToList();
            if (encoders.Count == 0) return;

            text.Append("\n## Relative encoders\n\n");
            text.Append("Knobs that report a step: the panel sends the command, the direction (0 is down, 1 is up) and the step as three digits. ");
            text.Append("The axis gives the step with its sign. The button of the direction is pressed once for every message, whatever the step is.\n\n");
            text.Append("| Command | Label | Axis | Button down | Button up | Notes |\n");
            text.Append("|---|---|---|---|---|---|\n");
            foreach (var encoder in encoders)
            {
                text.Append("| ").Append(Cell(encoder.Command)).Append(" | ").Append(Cell(encoder.Label)).Append(" | ")
                    .Append(encoder.AxisId.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                    .Append(encoder.DecreaseButton?.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                    .Append(encoder.IncreaseButton?.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                    .Append(Cell(encoder.Description)).Append(" |\n");
            }
        }

        // Knobs with a fixed range, which report where they stand.
        private static void AppendPositionKnobs(StringBuilder text, CpFlightDeviceDescription device)
        {
            var encoders = device.Encoders.Where(encoder => encoder.Kind == CpFlightEncoderKind.Position).ToList();
            if (encoders.Count == 0) return;

            text.Append("\n## Knob positions\n\n");
            text.Append("Knobs with a fixed range: the panel sends the command followed by where the knob stands, also at the start. ");
            text.Append("The position is sent to the simulator again when a config starts and when an aircraft is loaded. ");
            text.Append("A number above \"Off above\" means that the knob is switched off: its button is released and the axis keeps its last value.\n\n");
            text.Append("| Command | Label | Axis | Off above | On button | Notes |\n");
            text.Append("|---|---|---|---|---|---|\n");
            foreach (var encoder in encoders)
            {
                text.Append("| ").Append(Cell(encoder.Command)).Append(" | ").Append(Cell(encoder.Label)).Append(" | ")
                    .Append(encoder.AxisId.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                    .Append(encoder.OffAbove?.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                    .Append(encoder.OnButton?.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                    .Append(Cell(encoder.Description)).Append(" |\n");
            }
        }

        // The screen and the lamps of an Ethernet CDU.
        private static void AppendCdu(StringBuilder text, CpFlightCduInfo cdu)
        {
            if (cdu is null) return;

            text.Append("\n## Side\n\n");
            text.Append("The keys above are those of the side `").Append(cdu.Side.Id).Append("` (").Append(cdu.Side.Label).Append("). ");
            text.Append("The CDU shows the pages MobiFlight receives on `").Append(cdu.Side.PageFeed).Append("`.\n");

            var messages = cdu.Messages;
            text.Append("\n## Messages to the CDU\n\n");
            text.Append("Every message starts with `").Append(messages.Start).Append("` and ends with `").Append(messages.End).Append("`. ");
            text.Append("Sent once after connecting: ").Append(messages.OnConnect.Count == 0 ? "nothing" : string.Join(", ", messages.OnConnect.Select(message => $"`{message}`"))).Append(".\n");

            var screen = cdu.Screen;
            text.Append("\n## Screen\n\n");
            text.Append("An area is sent as a whole when something in it changed: the command, then its rows. ");
            text.Append("Every row starts with `").Append(screen.RowStart).Append("`; a size or colour code is sent only where it changes.\n\n");
            text.Append("| Area | Rows | Command |\n|---|---|---|\n");
            foreach (var area in screen.Areas)
            {
                text.Append("| ").Append(Cell(area.Name)).Append(" | ").Append(area.FirstRow).Append(" to ").Append(area.LastRow).Append(" | ").Append(Cell(area.Command)).Append(" |\n");
            }

            text.Append("\n| MobiFlight | Meaning | Sent |\n|---|---|---|\n");
            foreach (var code in screen.Sizes.Concat(screen.Colours).Concat(screen.CharacterNames))
            {
                text.Append("| ").Append(Cell(code.MobiFlight)).Append(" | ").Append(Cell(code.Name)).Append(" | ").Append(Cell(DescribeBytes(code.Send))).Append(" |\n");
            }

            text.Append("\n## Lamps\n\n");
            text.Append("All lamps are sent together, as `").Append(cdu.Lamps.Command).Append("` with `").Append(cdu.Lamps.On).Append("` for a lamp that is on and `")
                .Append(cdu.Lamps.Off).Append("` for one that is off, in this order. Each lamp is an output of its own in MobiFlight.\n\n");
            text.Append("| Position | Output | Notes |\n|---|---|---|\n");
            foreach (var lamp in cdu.Lamps.Positions)
            {
                text.Append("| ").Append(lamp.Position).Append(" | ").Append(Cell(lamp.Id)).Append(" | ").Append(Cell(lamp.Description)).Append(" |\n");
            }
        }

        // A character that cannot be printed is shown by its byte, for example "byte B0".
        private static string DescribeBytes(string sent)
            => sent.All(character => character is > ' ' and <= '~')
                ? sent
                : "byte " + string.Join(" ", sent.Select(character => ((int)character).ToString("X2", CultureInfo.InvariantCulture)));

        // Lists the command of each state, for example "0 = L1127, 1 = L0127". Off is always shown, because an output
        // without an off command sends nothing for it.
        private static string DescribeStates(CpFlightOutputInfo output)
        {
            var parts = output.States.Keys.Append(CpFlightOutputInfo.OffState).Distinct().Order()
                .Select(state => state + " = " + (output.ToCommand(state) ?? "nothing sent"));
            return string.Join(", ", parts);
        }

        // Keeps a value on one table row: pipes would split the cell and line breaks would end the row.
        private static string Cell(string value)
            => (value ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
    }
}
