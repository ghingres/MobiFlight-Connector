using System;
using System.Globalization;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Turns the value text of a MobiFlight output config into the V command payload, clamped to what the panel can
    /// show. The firmware itself may still round a value (altitude and V/S are truncated to hundreds on firmware 116).
    /// </summary>
    public static class CpFlightMcp737DisplayFormatter
    {
        public const int SpeedMin = 100;
        public const int SpeedMax = 400;
        public const int MachMinHundredths = 40;
        public const int MachMaxHundredths = 99;
        public const int AltitudeMax = 50000;
        public const int VerticalSpeedMax = 6000;

        /// <summary>Returns the full V command (e.g. "V02 250"), or false when the text is not a number.</summary>
        public static bool TryFormat(int index, string text, out string command)
        {
            command = null;
            if (!TryParseNumber(text, out double value)) return false;

            string payload;
            switch (index)
            {
                case 1:
                case 3:
                case 6:
                    payload = " " + WrapDegrees(value).ToString("D3", CultureInfo.InvariantCulture);
                    break;
                case 2:
                    payload = FormatSpeed(value);
                    break;
                case 4:
                    int feet = (int)Math.Round(Clamp(value, 0, AltitudeMax), MidpointRounding.AwayFromZero);
                    // The panel keeps hundreds only; truncating here keeps equal displays equal.
                    payload = (feet / 100 * 100).ToString("D5", CultureInfo.InvariantCulture);
                    break;
                case 5:
                    int fpm = (int)Math.Round(Clamp(value, -VerticalSpeedMax, VerticalSpeedMax), MidpointRounding.AwayFromZero);
                    // A sign is required: an unsigned payload garbles the window.
                    payload = (fpm < 0 ? "-" : "+") + Math.Abs(fpm).ToString("D4", CultureInfo.InvariantCulture);
                    break;
                default:
                    return false;
            }

            command = CpFlightMcp737Protocol.Display(index, payload);
            return true;
        }

        /// <summary>Accepts "250", " 250 ", "0.78", ".78", "0,78", "-1500", "+1500".</summary>
        public static bool TryParseNumber(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (t.IndexOf('.') < 0) t = t.Replace(',', '.');
            const NumberStyles styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
            return double.TryParse(t, styles, CultureInfo.InvariantCulture, out value)
                && !double.IsNaN(value) && !double.IsInfinity(value);
        }

        // Values below 1 are Mach (0.78); everything else is knots.
        private static string FormatSpeed(double value)
        {
            if (value > 0 && value < 1)
            {
                int hundredths = (int)Math.Round(value * 100, MidpointRounding.AwayFromZero);
                hundredths = Math.Min(MachMaxHundredths, Math.Max(MachMinHundredths, hundredths));
                return " ." + hundredths.ToString("D2", CultureInfo.InvariantCulture);
            }

            int knots = (int)Math.Round(Clamp(value, SpeedMin, SpeedMax), MidpointRounding.AwayFromZero);
            return " " + knots.ToString("D3", CultureInfo.InvariantCulture);
        }

        // 360 and above are ignored by the panel, so degrees wrap here.
        private static int WrapDegrees(double value)
        {
            int degrees = (int)Math.Round(value, MidpointRounding.AwayFromZero);
            return ((degrees % 360) + 360) % 360;
        }

        private static double Clamp(double value, double min, double max)
            => Math.Min(max, Math.Max(min, value));
    }
}
