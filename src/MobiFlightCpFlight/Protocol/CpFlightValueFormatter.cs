using System;
using System.Collections.Generic;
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
        // NAV and COM frequencies have four digits on the wire: 114.20 is 1420. The leading 1 is never sent.
        private const int FrequencyDigits = 4;
        private const int LeadingHundredths = 10000;
        private const double HundredthsPerMhz = 100;
        private const double ThousandthsPerMhz = 1000;

        // COM channels are 25 kHz apart and the panel leaves the third decimal out: 123.22 is 123.225 and 123.27 is 123.275.
        private const double MissingComMhz = 0.005;

        /// <summary>What the kinds of values differ in.</summary>
        /// <param name="Encoding">How the raw numbers are encoded.</param>
        /// <param name="CommandCount">The number of commands the value has.</param>
        /// <param name="Columns">The characters MobiFlight shows, for example six for "114.20".</param>
        /// <param name="NumberFormat">How the raw number is written in a command: CPFlight's lists fill a COM number up to five digits.</param>
        private sealed record KindFormat(CpFlightValueEncoding Encoding, int CommandCount, int Columns, string NumberFormat);

        private static readonly Dictionary<CpFlightValueKind, KindFormat> formats = new()
        {
            [CpFlightValueKind.NavFrequency] = new(CpFlightValueEncoding.Bcd, CommandCount: 1, Columns: 6, NumberFormat: "D1"),
            [CpFlightValueKind.ComFrequency] = new(CpFlightValueEncoding.Bcd, CommandCount: 1, Columns: 7, NumberFormat: "D5")
        };

        /// <summary>How the raw numbers of this kind of value are encoded.</summary>
        internal static CpFlightValueEncoding EncodingOf(CpFlightValueKind kind) => formats[kind].Encoding;

        /// <summary>The number of commands this kind of value has.</summary>
        internal static int CommandCountOf(CpFlightValueKind kind) => formats[kind].CommandCount;

        /// <summary>The characters MobiFlight shows for this kind of value: six for "114.20".</summary>
        public static int ColumnsOf(CpFlightValueKind kind) => formats[kind].Columns;

        /// <summary>
        /// Reads the raw number the panel sent, for example 5152 as 114.2. False when it cannot be a value of this kind.
        /// </summary>
        public static bool TryDecode(CpFlightValueInfo value, long rawValue, out double number)
        {
            ArgumentNullException.ThrowIfNull(value);
            number = 0;

            // The digits of a BCD number are the digits of its hexadecimal form, so a letter means that it is not one.
            var text = rawValue.ToString("X", CultureInfo.InvariantCulture);
            if (rawValue < 0 || text.Length > FrequencyDigits || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int hundredths)) return false;

            number = ToMhz(value.Kind, hundredths);
            return true;
        }

        /// <summary>
        /// Builds the command that sets the value on the panel, for example "E0035025152" for 114.2. False when the text is
        /// no number or the number is outside the limits of the value, such as the 0 of a simulator that is not ready.
        /// </summary>
        /// <param name="value">The value of the device file.</param>
        /// <param name="text">The text the config gave.</param>
        /// <param name="command">The ready-to-send command.</param>
        /// <param name="number">The number the panel then stands on, as <see cref="TryDecode"/> would read it.</param>
        public static bool TryEncode(CpFlightValueInfo value, string text, out string command, out double number)
        {
            ArgumentNullException.ThrowIfNull(value);
            command = null;

            if (!CpFlightMcp737DisplayFormatter.TryParseNumber(text, out number)) return false;
            if (!(number >= value.Min && number <= value.Max)) return false;

            // A COM frequency loses its third decimal, as it does when the panel sends one; any other is rounded.
            var hundredths = value.Kind == CpFlightValueKind.ComFrequency
                ? (int)(Math.Round(number * ThousandthsPerMhz) / 10)
                : (int)Math.Round(number * HundredthsPerMhz, MidpointRounding.AwayFromZero);
            hundredths -= LeadingHundredths;

            var digits = hundredths.ToString(CultureInfo.InvariantCulture);
            if (hundredths < 0 || digits.Length > FrequencyDigits) return false;

            number = ToMhz(value.Kind, hundredths);
            var rawValue = int.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            command = value.Command + rawValue.ToString(formats[value.Kind].NumberFormat, CultureInfo.InvariantCulture);
            return true;
        }

        // The four digits as MHz: 1420 is 114.20, and for COM 2322 is 123.225.
        private static double ToMhz(CpFlightValueKind kind, int hundredths)
        {
            var mhz = (LeadingHundredths + hundredths) / HundredthsPerMhz;
            var leavesOutDecimal = kind == CpFlightValueKind.ComFrequency && hundredths % 10 is (2 or 7);
            return Math.Round(leavesOutDecimal ? mhz + MissingComMhz : mhz, 3);
        }
    }
}
