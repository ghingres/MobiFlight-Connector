using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MobiFlightCpFlight.Values;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Turns the raw number in the message of a value into the number a config works with (114.2 MHz), and back into the
    /// commands the panel accepts. Pure functions.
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

        // An ADF frequency in tenths of a kHz has the digits T HHH t: 1232.7 is 12327.
        private const double TenthsPerKhz = 10;
        private const int TenthsPerThousandKhz = 10000;
        private const int MaxMiddleDigits = 0x999;

        // A transponder code has four digits, and none of them is an 8 or a 9.
        private const int CodeDigits = 4;
        private const int MaxCodeDigit = 7;

        /// <summary>What the kinds of values differ in.</summary>
        /// <param name="Encoding">How the raw numbers are encoded.</param>
        /// <param name="Columns">The characters MobiFlight shows, for example six for "114.20".</param>
        /// <param name="NumberFormats">How the raw number of each command is written, as in CPFlight's lists: a COM number is filled up to five digits. One format per command.</param>
        private sealed record KindFormat(CpFlightValueEncoding Encoding, int Columns, string[] NumberFormats);

        private static readonly Dictionary<CpFlightValueKind, KindFormat> formats = new()
        {
            [CpFlightValueKind.NavFrequency] = new(CpFlightValueEncoding.Bcd, Columns: 6, NumberFormats: ["D1"]),
            [CpFlightValueKind.ComFrequency] = new(CpFlightValueEncoding.Bcd, Columns: 7, NumberFormats: ["D5"]),
            [CpFlightValueKind.TransponderCode] = new(CpFlightValueEncoding.Bcd, Columns: 4, NumberFormats: ["D5"]),
            [CpFlightValueKind.AdfFrequency] = new(CpFlightValueEncoding.Bcd, Columns: 6, NumberFormats: ["D3", "D4"]),
            [CpFlightValueKind.PlainNumber] = new(CpFlightValueEncoding.Unsigned, Columns: 6, NumberFormats: ["D1"])
        };

        /// <summary>How the raw numbers of this kind of value are encoded.</summary>
        internal static CpFlightValueEncoding EncodingOf(CpFlightValueKind kind) => formats[kind].Encoding;

        /// <summary>The number of commands this kind of value has.</summary>
        internal static int CommandCountOf(CpFlightValueKind kind) => formats[kind].NumberFormats.Length;

        /// <summary>The characters MobiFlight shows for this kind of value: six for "114.20".</summary>
        public static int ColumnsOf(CpFlightValueKind kind) => formats[kind].Columns;

        /// <summary>
        /// Reads the raw numbers the panel sent, for example 5152 as 114.2. False when they cannot be a value of this kind.
        /// </summary>
        /// <param name="value">The value of the device file.</param>
        /// <param name="rawValues">One number per command, in the order of the device file.</param>
        /// <param name="number">The number a config works with.</param>
        public static bool TryDecode(CpFlightValueInfo value, IReadOnlyList<long> rawValues, out double number)
        {
            ArgumentNullException.ThrowIfNull(value);
            ArgumentNullException.ThrowIfNull(rawValues);
            number = 0;
            if (rawValues.Count != CommandCountOf(value.Kind)) return false;

            if (value.Kind == CpFlightValueKind.PlainNumber)
            {
                number = rawValues[0];
                return rawValues[0] >= 0;
            }

            if (value.Kind == CpFlightValueKind.AdfFrequency) return TryDecodeAdf(rawValues[0], rawValues[1], out number);

            if (value.Kind == CpFlightValueKind.TransponderCode)
            {
                if (!TryReadDigits(rawValues[0], CodeDigits, out int code) || !IsTransponderCode(code)) return false;

                number = code;
                return true;
            }

            if (!TryReadDigits(rawValues[0], FrequencyDigits, out int hundredths)) return false;

            number = ToMhz(value.Kind, hundredths);
            return true;
        }

        /// <summary>
        /// Builds the commands that set the value on the panel, for example "E0035025152" for 114.2. False when the text is
        /// no number or the number is outside the limits of the value, such as the 0 of a simulator that is not ready.
        /// </summary>
        /// <param name="value">The value of the device file.</param>
        /// <param name="text">The text the config gave.</param>
        /// <param name="commands">The ready-to-send commands, in the order of the device file.</param>
        /// <param name="number">The number the panel then stands on, as <see cref="TryDecode"/> would read it.</param>
        public static bool TryEncode(CpFlightValueInfo value, string text, out IReadOnlyList<string> commands, out double number)
        {
            ArgumentNullException.ThrowIfNull(value);
            commands = [];

            if (!CpFlightMcp737DisplayFormatter.TryParseNumber(text, out number)) return false;
            if (!(number >= value.Min && number <= value.Max)) return false;

            if (!TryToRawValues(value.Kind, number, out var rawValues) || !TryDecode(value, rawValues, out number)) return false;

            var numberFormats = formats[value.Kind].NumberFormats;
            commands = value.Parts.Select((part, index) => part.Command + rawValues[index].ToString(numberFormats[index], CultureInfo.InvariantCulture)).ToList();
            return true;
        }

        /// <summary>The raw number of each command for a number of this kind. False when it does not fit in the messages.</summary>
        public static bool TryToRawValues(CpFlightValueKind kind, double number, out IReadOnlyList<long> rawValues)
        {
            rawValues = [];

            // Never sent to the panel, so there is nothing to build.
            if (kind == CpFlightValueKind.PlainNumber) return false;

            if (kind == CpFlightValueKind.AdfFrequency)
            {
                var tenths = (int)Math.Round(number * TenthsPerKhz, MidpointRounding.AwayFromZero);
                var thousands = tenths / TenthsPerThousandKhz;
                if (tenths < 0 || thousands > 9) return false;

                rawValues = [(thousands << 8) | (tenths % 10), ToBcd(tenths % TenthsPerThousandKhz / 10)];
                return true;
            }

            if (kind == CpFlightValueKind.TransponderCode)
            {
                var code = (int)Math.Round(number, MidpointRounding.AwayFromZero);
                if (!IsTransponderCode(code)) return false;

                rawValues = [ToBcd(code)];
                return true;
            }

            // A COM frequency loses its third decimal, as it does when the panel sends one; any other is rounded.
            var hundredths = kind == CpFlightValueKind.ComFrequency
                ? (int)(Math.Round(number * ThousandthsPerMhz) / 10)
                : (int)Math.Round(number * HundredthsPerMhz, MidpointRounding.AwayFromZero);
            hundredths -= LeadingHundredths;
            if (hundredths is < 0 or >= LeadingHundredths) return false;

            rawValues = [ToBcd(hundredths)];
            return true;
        }

        private static bool IsTransponderCode(int code)
            => code >= 0 && code.ToString(CultureInfo.InvariantCulture) is var digits && digits.Length <= CodeDigits && digits.All(digit => digit - '0' <= MaxCodeDigit);

        private static bool TryDecodeAdf(long outerDigits, long middleDigits, out double number)
        {
            number = 0;
            var thousands = outerDigits >> 8;
            var tenths = outerDigits & 0xFF;
            if (outerDigits < 0 || thousands > 9 || tenths > 9 || middleDigits > MaxMiddleDigits) return false;
            if (!TryReadDigits(middleDigits, FrequencyDigits, out int middle)) return false;

            number = Math.Round((thousands * TenthsPerThousandKhz + middle * 10 + tenths) / TenthsPerKhz, 1);
            return true;
        }

        // The digits of a BCD number are the digits of its hexadecimal form, so a letter means that it is not one.
        private static bool TryReadDigits(long rawValue, int maxDigits, out int digits)
        {
            digits = 0;
            var text = rawValue.ToString("X", CultureInfo.InvariantCulture);
            return rawValue >= 0 && text.Length <= maxDigits && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out digits);
        }

        private static long ToBcd(int digits)
            => long.Parse(digits.ToString(CultureInfo.InvariantCulture), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

        // The four digits as MHz: 1420 is 114.20, and for COM 2322 is 123.225.
        private static double ToMhz(CpFlightValueKind kind, int hundredths)
        {
            var mhz = (LeadingHundredths + hundredths) / HundredthsPerMhz;
            var leavesOutDecimal = kind == CpFlightValueKind.ComFrequency && hundredths % 10 is (2 or 7);
            return Math.Round(leavesOutDecimal ? mhz + MissingComMhz : mhz, 3);
        }
    }
}
