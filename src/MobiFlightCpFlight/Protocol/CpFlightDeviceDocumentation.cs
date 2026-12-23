using System;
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
            text.Append("Messages the panel sends as `K<id>`. A momentary key is reported when it is released. ");
            text.Append("A two-position switch sends its \"on\" key or its \"off\" key; the off key id is always the on key id plus one.\n\n");
            text.Append("| Message | Label | Kind | Notes |\n");
            text.Append("|---|---|---|---|\n");
            foreach (var key in device.Keys)
            {
                text.Append("| K").Append(key.KeyId.ToString("D3")).Append(" | ").Append(Cell(key.Label)).Append(" | ")
                    .Append(key.Kind).Append(" | ").Append(Cell(key.Description)).Append(" |\n");
            }

            text.Append("\n## Outputs\n\n");
            text.Append("LEDs and functions the host sets with an `L` command, or an `X` command for display windows. \"Repeat\" means the command is sent a second time shortly after, ");
            text.Append("to cover a command the panel missed. \"Clear at stop\" means the output is turned off when the config stops.\n\n");
            text.Append("| Id | Component | State to command | Repeat | Clear at stop | Notes |\n");
            text.Append("|---|---|---|---|---|---|\n");
            foreach (var output in device.Outputs)
            {
                text.Append("| ").Append(Cell(output.Id)).Append(" | ").Append(output.Component.ToString("D2")).Append(" | ")
                    .Append(DescribeStates(output)).Append(" | ").Append(output.VerifyAfterSend ? "yes" : "no").Append(" | ")
                    .Append(output.ClearAtStop ? "yes" : "no").Append(" | ").Append(Cell(output.Description)).Append(" |\n");
            }

            text.Append("\n## Displays\n\n");
            text.Append("Numeric windows, written with a `V` command. Turning the matching knob on the panel reports the new value.\n\n");
            text.Append("| Message | Id | Label | Notes |\n");
            text.Append("|---|---|---|---|\n");
            foreach (var display in device.Displays)
            {
                text.Append("| V").Append(display.DisplayIndex.ToString("D2")).Append(" | ").Append(Cell(display.DisplayId)).Append(" | ")
                    .Append(Cell(display.Label)).Append(" | ").Append(Cell(display.Description)).Append(" |\n");
            }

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

        // Lists the command sent for each state the output distinguishes, for example "0 = L1127, 1 = L0127".
        private static string DescribeStates(CpFlightOutputInfo output)
        {
            var statesToShow = output.Kind == CpFlightOutputKind.SpeedLetter ? new[] { 0, 1, 2 } : new[] { 0, 1 };
            var parts = statesToShow.Select(state => state + " = " + (output.ToCommand(state) ?? "nothing sent"));
            return string.Join(", ", parts);
        }

        // Keeps a value on one table row: pipes would split the cell and line breaks would end the row.
        private static string Cell(string value)
            => (value ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
    }
}
