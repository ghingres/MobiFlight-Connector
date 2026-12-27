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
                ValidateDisplayTest(problems, display, outputIds);
            }

            ValidateValues(problems, values ?? []);

            return problems;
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
                if (!CpFlightMcp737DisplayFormatter.TryFormat(display.DisplayIndex, value, out _))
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
