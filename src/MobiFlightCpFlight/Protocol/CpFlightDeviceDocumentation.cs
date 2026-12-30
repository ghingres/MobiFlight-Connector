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
                text.Append("| ").Append(Cell(key.Command)).Append(" | ").Append(key.Button?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(" | ")
                    .Append(Cell(key.Label)).Append(" | ").Append(key.Kind).Append(" | ").Append(Cell(key.GroupLabel)).Append(" | ")
                    .Append(Cell(key.Description)).Append(" |\n");
            }

            AppendOutputs(text, device);
            AppendEncoders(text, device);
            AppendRelativeEncoders(text, device);
            AppendDisplays(text, device);

            AppendValues(text, device);

            return text.ToString();
        }

        // The Values section only appears for a device whose file declares values, so the pages of the MCP737 models stay as they are.
        private static void AppendValues(StringBuilder text, CpFlightDeviceDescription device)
        {
            if (device.Values.Count == 0) return;

            text.Append("\n## Values\n\n");
            text.Append("Numbers the module and the host exchange at FSUIPC style offsets. An offset is four hex digits; a value is stored as the raw number the module sends ");
            text.Append("(for example a BCD frequency such as 114.20 is 0x1420). A value with several parts is spread over several offsets.\n\n");
            text.Append("| Id | Label | Offsets | Notes |\n");
            text.Append("|---|---|---|---|\n");
            foreach (var value in device.Values)
            {
                text.Append("| ").Append(Cell(value.Id)).Append(" | ").Append(Cell(value.Label)).Append(" | ")
                    .Append(Cell(DescribeParts(value))).Append(" | ").Append(Cell(value.Description)).Append(" |\n");
            }
        }

        // For example "0350, 2 bytes, Bcd" or "Main: 034C, 2 bytes, Bcd; Extension: 0356, 2 bytes, Bcd".
        private static string DescribeParts(CpFlightValueInfo value)
        {
            var parts = value.Parts.Select(part =>
            {
                var scale = part.Scale is null ? string.Empty : ", scale " + part.Scale.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var name = string.IsNullOrEmpty(part.Name) ? string.Empty : part.Name + ": ";
                return name + part.Offset.ToString("X4") + ", " + part.Size + " byte" + (part.Size == 1 ? string.Empty : "s") + ", " + part.Encoding + scale;
            });
            return string.Join("; ", parts);
        }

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
            text.Append("Numeric windows. The host writes one by sending the command followed by the value.\n\n");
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
