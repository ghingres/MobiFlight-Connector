using System.Collections.Generic;
using System.Linq;
using MobiFlightCpFlight.Values;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Checks the rules that the JSON schema cannot express because they span several entries.
    /// The schema already guarantees the shape of every single entry (required fields, number ranges, allowed kinds).
    /// </summary>
    public static class CpFlightDeviceDescriptionValidator
    {
        /// <summary>
        /// Returns one readable sentence per problem found; an empty list means the description is usable.
        /// Used on the raw entries (before a <see cref="CpFlightDeviceDescription"/> exists) so that duplicate ids
        /// are reported instead of throwing.
        /// </summary>
        /// <param name="values">The named values of the file; null means the file has none.</param>
        public static List<string> Validate(IReadOnlyList<CpFlightKeyInfo> keys,
            IReadOnlyList<CpFlightOutputInfo> outputs, IReadOnlyList<CpFlightDisplayInfo> displays,
            IReadOnlyList<CpFlightValueInfo> values = null)
        {
            List<string> problems = [];

            ReportDuplicates(problems, keys.Select(key => key.KeyId), "key id");
            ReportDuplicates(problems, outputs.Select(output => output.Id), "output id");
            // L and X commands are separate families, so a window component (X) may equal an LED component (L).
            ReportDuplicates(problems, outputs.Where(output => output.Kind != CpFlightOutputKind.DisplayWindow).Select(output => output.Component), "output component number");
            ReportDuplicates(problems, outputs.Where(output => output.Kind == CpFlightOutputKind.DisplayWindow).Select(output => output.Component), "display window component number");
            ReportDuplicates(problems, displays.Select(display => display.DisplayIndex), "display index");
            ReportDuplicates(problems, displays.Select(display => display.DisplayId), "display id");

            foreach (var key in keys)
            {
                if (key.Kind == CpFlightKeyKind.SwitchOn && !IsKind(keys, key.KeyId + 1, CpFlightKeyKind.SwitchOff))
                {
                    problems.Add($"Key {key.KeyId} ('{key.Label}') is a SwitchOn key, so key {key.KeyId + 1} must exist and be its SwitchOff key.");
                }

                if (key.Kind == CpFlightKeyKind.SwitchOff && !IsKind(keys, key.KeyId - 1, CpFlightKeyKind.SwitchOn))
                {
                    problems.Add($"Key {key.KeyId} ('{key.Label}') is a SwitchOff key, so key {key.KeyId - 1} must exist and be its SwitchOn key.");
                }
            }

            // An output id and a display id end up in the same MobiFlight definition, so they must not clash.
            var outputIds = new HashSet<string>(outputs.Select(output => output.Id));
            foreach (var display in displays.Where(display => outputIds.Contains(display.DisplayId)))
            {
                problems.Add($"Display id '{display.DisplayId}' is also used by an output; ids must be unique across outputs and displays.");
            }

            foreach (var display in displays)
            {
                ValidateDisplayFormat(problems, display);
                ValidateDisplayTest(problems, display, outputIds);
            }

            ValidateRewrittenDisplays(problems, outputs, displays);

            // Without the state after the start, "lit" would be sent to a panel that is lit already.
            foreach (var output in outputs.Where(output => output.Kind == CpFlightOutputKind.Battery && output.StateAfterStart is null))
            {
                problems.Add($"Output '{output.Id}' is a Battery output, so it needs StateAfterStart: the state the panel has when a session starts.");
            }

            ValidateValues(problems, values ?? []);

            return problems;
        }

        /// <summary>
        /// Checks what the generated MobiFlight joystick definition needs: one use of every axis id and byte, a column
        /// count for every window, and the instance name the program looks for. The byte, column and name rules only
        /// apply to a file with a Joystick block. Returns one readable sentence per problem.
        /// </summary>
        /// <param name="model">The model name of the file.</param>
        /// <param name="joystick">The Joystick block, or null when the file has none.</param>
        public static List<string> ValidateJoystick(string model, CpFlightJoystickInfo joystick, IReadOnlyList<CpFlightKeyInfo> keys,
            IReadOnlyList<CpFlightOutputInfo> outputs, IReadOnlyList<CpFlightDisplayInfo> displays, IReadOnlyList<CpFlightInputAxisInfo> inputAxes)
        {
            List<string> problems = [];

            ReportDuplicates(problems, displays.Where(display => display.AxisId is not null).Select(display => display.AxisId.Value)
                .Concat(inputAxes.Select(axis => axis.AxisId)), "axis id");
            ReportDuplicates(problems, inputAxes.Select(axis => axis.DisplayIndex), "input axis index");

            foreach (var axis in inputAxes.Where(axis => displays.Any(display => display.DisplayIndex == axis.DisplayIndex)))
            {
                problems.Add($"Input axis '{axis.Label}' has the index {axis.DisplayIndex}, which a display uses; give that display the AxisId instead.");
            }

            foreach (var key in keys.Where(key => key.Kind == CpFlightKeyKind.SwitchOff && key.JoystickLabel != key.Label))
            {
                problems.Add($"Key {key.KeyId} ('{key.Label}') is a SwitchOff key, so its JoystickLabel is never shown; put it on key {key.KeyId - 1}.");
            }

            if (joystick is null) return problems;

            var expectedName = CpFlightJoystickInfo.InstanceNameFor(model);
            if (joystick.InstanceName != expectedName)
            {
                problems.Add($"The Joystick block has the InstanceName '{joystick.InstanceName}', but it must be '{expectedName}'.");
            }

            ReportDuplicates(problems, outputs.Select(output => output.JoystickByte).Concat(displays.Select(display => display.DisplayIndex)),
                "joystick byte (an output's Component or JoystickByte, or a display's Index)");

            foreach (var display in displays.Where(display => display.Columns == 0))
            {
                problems.Add($"Display '{display.DisplayId}' needs Columns, because the file has a Joystick block.");
            }

            return problems;
        }

        // RewritesDisplay must name a display of the file. A MachMode output needs one: without it the speed window would
        // keep showing the value the panel stored for the other mode, and nothing would say why.
        private static void ValidateRewrittenDisplays(List<string> problems, IReadOnlyList<CpFlightOutputInfo> outputs,
            IReadOnlyList<CpFlightDisplayInfo> displays)
        {
            foreach (var output in outputs)
            {
                if (output.RewritesDisplay is null)
                {
                    if (output.Kind == CpFlightOutputKind.MachMode)
                    {
                        problems.Add($"Output '{output.Id}' is a MachMode output, so it needs RewritesDisplay with the id of the speed display.");
                    }

                    continue;
                }

                if (!displays.Any(display => display.DisplayId == output.RewritesDisplay))
                {
                    problems.Add($"Output '{output.Id}' has the display '{output.RewritesDisplay}' in RewritesDisplay, which the file does not declare.");
                }
            }
        }

        // The limits of a window must be in order and fit its digits, so a wrong file never makes the panel show nonsense.
        private static void ValidateDisplayFormat(List<string> problems, CpFlightDisplayInfo display)
        {
            var format = display.Format;
            if (format is null || format.Kind == CpFlightDisplayFormatKind.Degrees) return;

            if (format.Min >= format.Max)
            {
                problems.Add($"Display '{display.DisplayId}' has a Format whose Min ({format.Min}) is not below its Max ({format.Max}).");
            }

            if (format.Kind == CpFlightDisplayFormatKind.SpeedOrMach)
            {
                if (format.MachMin >= format.MachMax)
                {
                    problems.Add($"Display '{display.DisplayId}' has a Format whose MachMin is not below its MachMax.");
                }

                return;
            }

            if (format.Kind == CpFlightDisplayFormatKind.Number && format.Min < 0)
            {
                problems.Add($"Display '{display.DisplayId}' has a Format of Kind Number with a Min below 0; use SignedNumber.");
            }

            var longest = System.Math.Max(System.Math.Abs((long)format.Min), System.Math.Abs((long)format.Max)).ToString().Length;
            if (longest > format.Digits)
            {
                problems.Add($"Display '{display.DisplayId}' has a Format whose limits need {longest} digits, but Digits is {format.Digits}.");
            }
        }

        // The test fields of a display: every output a list names must exist, and every value must be one the window can
        // show, so a mistake in the file is reported when it loads and not while a panel is being tested.
        private static void ValidateDisplayTest(List<string> problems, CpFlightDisplayInfo display, HashSet<string> outputIds)
        {
            var listed = display.BeforeTest.Select(requirement => ("BeforeTest", requirement))
                .Concat(display.AfterTest.Select(requirement => ("AfterTest", requirement)));
            foreach (var (listName, requirement) in listed)
            {
                if (!outputIds.Contains(requirement.OutputId))
                {
                    problems.Add($"Display '{display.DisplayId}' lists output '{requirement.OutputId}' in {listName}, which the file does not declare.");
                }
            }

            var values = display.TestValues.ToList();
            if (!string.IsNullOrEmpty(display.StartValue)) values.Add(display.StartValue);

            foreach (var value in values)
            {
                if (!CpFlightMcp737DisplayFormatter.TryFormat(display, value, out _))
                {
                    problems.Add($"Display '{display.DisplayId}' has the value '{value}' in TestValues or StartValue, which the window cannot show.");
                }
            }
        }

        // Rules for the "Values" section: unique ids, unique part names, a scale exactly where the encoding needs one,
        // and no two offsets that overlap (a 4 byte value at 0350 also covers 0351 to 0353).
        private static void ValidateValues(List<string> problems, IReadOnlyList<CpFlightValueInfo> values)
        {
            ReportDuplicates(problems, values.Select(entry => entry.Id), "value id");

            foreach (var value in values.Where(entry => entry.IsMultiPart))
            {
                ReportDuplicates(problems, value.Parts.Select(entry => entry.Name), $"part name in value '{value.Id}'");

                foreach (var part in value.Parts.Where(entry => string.IsNullOrEmpty(entry.Name)))
                {
                    problems.Add($"Value '{value.Id}' has a part at offset {part.Offset:X4} without a Name; every part of a multi-part value needs one.");
                }
            }

            var owners = values.SelectMany(entry => entry.Parts.Select(entryPart => (Value: entry, Part: entryPart))).ToList();

            foreach (var (value, part) in owners)
            {
                if (part.Encoding == CpFlightValueEncoding.Scaled && part.Scale is null)
                {
                    problems.Add($"Value '{value.Id}' at offset {part.Offset:X4} is Scaled, so it needs a Scale.");
                }
                else if (part.Encoding != CpFlightValueEncoding.Scaled && part.Scale is not null)
                {
                    problems.Add($"Value '{value.Id}' at offset {part.Offset:X4} has a Scale, but only the Scaled encoding uses one.");
                }
            }

            for (var first = 0; first < owners.Count; first++)
            {
                for (var second = first + 1; second < owners.Count; second++)
                {
                    var a = owners[first];
                    var b = owners[second];
                    var overlap = a.Part.Offset < b.Part.Offset + b.Part.Size && b.Part.Offset < a.Part.Offset + a.Part.Size;
                    if (overlap)
                    {
                        problems.Add($"Value '{a.Value.Id}' (offset {a.Part.Offset:X4}, {a.Part.Size} byte(s)) overlaps value '{b.Value.Id}' (offset {b.Part.Offset:X4}, {b.Part.Size} byte(s)).");
                    }
                }
            }
        }

        private static bool IsKind(IReadOnlyList<CpFlightKeyInfo> keys, int keyId, CpFlightKeyKind expectedKind)
            => keys.Any(key => key.KeyId == keyId && key.Kind == expectedKind);

        private static void ReportDuplicates<T>(List<string> problems, IEnumerable<T> values, string what)
        {
            foreach (var duplicate in values.GroupBy(value => value).Where(group => group.Count() > 1))
            {
                problems.Add($"Duplicate {what} {duplicate.Key}: it is used {duplicate.Count()} times, but must be unique.");
            }
        }
    }
}
