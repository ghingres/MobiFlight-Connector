using System;
using System.Globalization;
using MobiFlightCpFlight.Values;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Turns the raw number in the message of a value into the number a config works with (114.2 MHz), and back into the
    /// command the panel accepts. Pure functions.
    /// </summary>
    public static class CpFlightValueFormatter
    {
        // A NAV frequency has four digits on the wire: 114.20 is 1420. The leading 1 is never sent.
        private const int NavDigits = 4;
        private const double NavLeadingMhz = 100;
        private const double HundredthsPerMhz = 100;

        /// <summary>How the raw numbers of this kind of value are encoded.</summary>
        internal static CpFlightValueEncoding EncodingOf(CpFlightValueKind kind) => kind switch
        {
            CpFlightValueKind.NavFrequency => CpFlightValueEncoding.Bcd,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind of value has no encoding.")
        };

        /// <summary>The number of commands this kind of value has.</summary>
        internal static int CommandCountOf(CpFlightValueKind kind) => kind switch
        {
            CpFlightValueKind.NavFrequency => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind of value has no command count.")
        };

        /// <summary>The characters MobiFlight shows for this kind of value: six for "114.20".</summary>
        public static int ColumnsOf(CpFlightValueKind kind) => kind switch
        {
            CpFlightValueKind.NavFrequency => 6,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind of value has no width.")
        };

        /// <summary>
        /// Reads the raw number the panel sent, for example 5152 as 114.2. False when it cannot be a value of this kind.
        /// </summary>
        public static bool TryDecode(CpFlightValueInfo value, long rawValue, out double number)
        {
            ArgumentNullException.ThrowIfNull(value);
            number = 0;

            // The digits of a BCD number are the digits of its hexadecimal form, so a letter means that it is not one.
            var text = rawValue.ToString("X", CultureInfo.InvariantCulture);
            if (rawValue < 0 || text.Length > NavDigits || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int hundredths)) return false;

            number = Math.Round(NavLeadingMhz + hundredths / HundredthsPerMhz, 2);
            return true;
        }

        /// <summary>
        /// Builds the command that sets the value on the panel, for example "E0035025152" for 114.2. False when the text is
        /// no number or the number is outside the limits of the value, such as the 0 of a simulator that is not ready.
        /// </summary>
        /// <param name="value">The value of the device file.</param>
        /// <param name="text">The text the config gave.</param>
        /// <param name="command">The ready-to-send command.</param>
        /// <param name="number">The number the panel will show.</param>
        public static bool TryEncode(CpFlightValueInfo value, string text, out string command, out double number)
        {
            ArgumentNullException.ThrowIfNull(value);
            command = null;

            if (!CpFlightMcp737DisplayFormatter.TryParseNumber(text, out number)) return false;

            number = Math.Round(number, 2, MidpointRounding.AwayFromZero);
            if (!(number >= value.Min && number <= value.Max)) return false;

            var hundredths = (int)Math.Round((number - NavLeadingMhz) * HundredthsPerMhz);
            var digits = hundredths.ToString(CultureInfo.InvariantCulture);
            if (hundredths < 0 || digits.Length > NavDigits) return false;

            var rawValue = int.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            command = value.Command + rawValue.ToString(CultureInfo.InvariantCulture);
            return true;
        }
    }
}
