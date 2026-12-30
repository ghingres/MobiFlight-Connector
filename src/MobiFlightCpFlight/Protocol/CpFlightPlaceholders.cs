using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Fills in the <c>{Name}</c> marks of a device file. One file can describe several modules that differ in a few
    /// characters only: "B0{Side}1" is B001 for the captain's EFIS panel (Side = 0) and B011 for the first officer's
    /// (Side = 1). The values come from the <c>Placeholders</c> of the module in <c>cpflight.config.json</c>.
    /// </summary>
    internal static partial class CpFlightPlaceholders
    {
        /// <summary>The entries of a file whose text is for people or tools and is never filled in ("$comment", "$schema").</summary>
        private const string IgnoredPropertyPrefix = "$";

        [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9]*)\}")]
        private static partial Regex Mark();

        /// <summary>Replaces every mark in the texts of <paramref name="document"/>, in place.</summary>
        /// <param name="document">The parsed device file.</param>
        /// <param name="placeholders">The value of each mark; null or empty when there are none.</param>
        /// <returns>
        /// One readable sentence for each mark without a value and for each value that no text uses, because both mean a
        /// typing mistake in one of the two files. Empty when everything fits.
        /// </returns>
        public static List<string> Fill(JObject document, IReadOnlyDictionary<string, string> placeholders)
        {
            placeholders ??= new Dictionary<string, string>();
            var used = new HashSet<string>();
            var unknown = new SortedSet<string>(System.StringComparer.Ordinal);

            foreach (var text in TextsOf(document).ToList())
            {
                text.Value = Mark().Replace((string)text.Value, match =>
                {
                    var name = match.Groups[1].Value;
                    if (!placeholders.TryGetValue(name, out var value))
                    {
                        unknown.Add(name);
                        return match.Value;
                    }

                    used.Add(name);
                    return value;
                });
            }

            return
            [
                .. unknown.Select(name => $"The file uses the placeholder {{{name}}}, but no value is given for it in the Placeholders of the module."),
                .. placeholders.Keys.Where(name => !used.Contains(name)).Select(name => $"The placeholder {name} has a value, but the file does not use {{{name}}}.")
            ];
        }

        private static IEnumerable<JValue> TextsOf(JObject document)
            => document.Properties()
                .Where(property => !property.Name.StartsWith(IgnoredPropertyPrefix, System.StringComparison.Ordinal))
                .SelectMany(property => property.Value is JContainer container ? container.DescendantsAndSelf() : [property.Value])
                .OfType<JValue>()
                .Where(value => value.Type == JTokenType.String);
    }
}
