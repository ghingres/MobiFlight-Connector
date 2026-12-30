using System;
using System.Text.RegularExpressions;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>How a number becomes the text of a V command. What each kind does is code; its limits are in the device file.</summary>
    public enum CpFlightDisplayFormatKind
    {
        /// <summary>A course or heading: three digits, wrapped into 000 to 359.</summary>
        Degrees,
        /// <summary>A value between 0 and 1 is Mach (.78), everything else is knots (250); each has its own limits.</summary>
        SpeedOrMach,
        /// <summary>A number without a sign, padded with zeros, for example the altitude (12300).</summary>
        Number,
        /// <summary>A number that always has its sign, for example the vertical speed (+1500).</summary>
        SignedNumber,
        /// <summary>A text that goes to the window as it is, when it fits a pattern, for example "ILS 109.50".</summary>
        Text
    }

    /// <summary>The <c>Format</c> block of a display in the device file: the kind of number the window shows and its limits.</summary>
    public sealed class CpFlightDisplayFormat
    {
        public CpFlightDisplayFormatKind Kind { get; }

        /// <summary>The lowest value sent (knots for a speed window). Not used for degrees.</summary>
        public int Min { get; }

        /// <summary>The highest value sent (knots for a speed window). Not used for degrees.</summary>
        public int Max { get; }

        /// <summary>The number of digits after the padding, without the sign. Only used for the two number kinds.</summary>
        public int Digits { get; }

        /// <summary>The value is cut down to a multiple of this, for example 100 for the altitude. Only used for the two number kinds.</summary>
        public int Step { get; }

        /// <summary>The lowest Mach number sent, for example 0.40. Only used for a speed window.</summary>
        public double MachMin { get; }

        /// <summary>The highest Mach number sent, for example 0.99. Only used for a speed window.</summary>
        public double MachMax { get; }

        /// <summary>The regular expression the whole text has to fit. Only used for a text window.</summary>
        public string Pattern { get; }

        /// <summary>The most characters the window shows. Only used for a text window.</summary>
        public int Length { get; }

        // A pattern that needs longer than this for a few characters is a mistake in the file.
        private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

        // Null when the file has no usable pattern.
        private readonly Regex textRule;

        /// <summary>False when the pattern of a text window is missing or is no regular expression.</summary>
        public bool HasUsablePattern => textRule is not null;

        /// <summary>
        /// True when a text window can show the text: it fits the pattern from the first to the last character and is not too
        /// long. Only printable ASCII is accepted, because the protocol has no other characters.
        /// </summary>
        public bool AcceptsText(string text)
        {
            if (textRule is null || string.IsNullOrEmpty(text) || text.Length > Length) return false;
            foreach (var character in text)
            {
                if (character is < ' ' or > '~') return false;
            }

            try
            {
                return textRule.IsMatch(text);
            }
            catch (RegexMatchTimeoutException)
            {
                // The caller reports the text as one the window cannot show.
                return false;
            }
        }

        private static Regex BuildTextRule(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return null;

            try
            {
                return new Regex($@"\A(?:{pattern})\z", RegexOptions.CultureInvariant, MatchTimeout);
            }
            catch (ArgumentException)
            {
                // The validator reports it, with the name of the display.
                return null;
            }
        }

        /// <summary>How many characters a value takes in the window: three for degrees, four for a speed (0.78), the digits and the sign for a number, the length for a text.</summary>
        public int Columns => Kind switch
        {
            CpFlightDisplayFormatKind.Degrees => 3,
            CpFlightDisplayFormatKind.SpeedOrMach => 4,
            CpFlightDisplayFormatKind.SignedNumber => Digits + 1,
            CpFlightDisplayFormatKind.Text => Length,
            _ => Digits
        };

        public CpFlightDisplayFormat(CpFlightDisplayFormatKind kind, int min = 0, int max = 0, int digits = 0, int step = 1,
            double machMin = 0, double machMax = 0, string pattern = null, int length = 0)
        {
            Kind = kind;
            Min = min;
            Max = max;
            Digits = digits;
            Step = step;
            MachMin = machMin;
            MachMax = machMax;
            Pattern = pattern ?? string.Empty;
            Length = length;
            textRule = kind == CpFlightDisplayFormatKind.Text ? BuildTextRule(pattern) : null;
        }
    }
}
