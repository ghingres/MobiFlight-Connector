using System.Collections.Generic;
using System.Linq;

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
        public static List<string> Validate(IReadOnlyList<CpFlightKeyInfo> keys,
            IReadOnlyList<CpFlightOutputInfo> outputs, IReadOnlyList<CpFlightDisplayInfo> displays)
        {
            var problems = new List<string>();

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

            return problems;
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
