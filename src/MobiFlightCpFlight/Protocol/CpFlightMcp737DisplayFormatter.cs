using System;
using System.Globalization;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Turns the value text of a MobiFlight output config into the V command payload, clamped to what the panel can
    /// show. The limits come from the Format of the display in the device file. The firmware itself may still round a value (altitude and V/S are truncated to hundreds on firmware 116).
    /// </summary>
    public static class CpFlightMcp737DisplayFormatter
    {
        /// <summary>
        /// Returns the full V command (e.g. "V02 250") for a window, or false when the text is not a number (or, for a
        /// text window, does not fit its pattern), the window is null or it has no format.
        /// </summary>
        /// <param name="display">The window, with its <see cref="CpFlightDisplayInfo.Format"/> from the device file.</param>
        public static bool TryFormat(CpFlightDisplayInfo display, string text, out string command)
        {
            command = null;
            var format = display?.Format;
            if (format is null) return false;

            if (format.Kind == CpFlightDisplayFormatKind.Text)
            {
                var windowText = text?.Trim();
                if (!format.AcceptsText(windowText)) return false;

                command = display.Command + windowText;
                return true;
            }

            if (!TryParseNumber(text, out double value)) return false;

            string payload;
            switch (format.Kind)
            {
                case CpFlightDisplayFormatKind.Degrees:
                    payload = " " + WrapDegrees(value).ToString("D3", CultureInfo.InvariantCulture);
                    break;
                case CpFlightDisplayFormatKind.SpeedOrMach:
                    payload = FormatSpeed(value, format);
                    break;
                case CpFlightDisplayFormatKind.Number:
                    payload = LimitNumber(value, format).ToString("D" + format.Digits, CultureInfo.InvariantCulture);
                    break;
                case CpFlightDisplayFormatKind.SignedNumber:
                    int signedNumber = LimitNumber(value, format);
                    // A sign is required: an unsigned payload garbles the window.
                    payload = (signedNumber < 0 ? "-" : "+") + Math.Abs(signedNumber).ToString("D" + format.Digits, CultureInfo.InvariantCulture);
                    break;
                default:
                    return false;
            }

            command = display.Command + payload;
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
        private static string FormatSpeed(double value, CpFlightDisplayFormat format)
        {
            if (value > 0 && value < 1)
            {
                int hundredths = ToHundredths(value);
                hundredths = Math.Min(ToHundredths(format.MachMax), Math.Max(ToHundredths(format.MachMin), hundredths));
                return " ." + hundredths.ToString("D2", CultureInfo.InvariantCulture);
            }

            int knots = (int)Math.Round(Clamp(value, format.Min, format.Max), MidpointRounding.AwayFromZero);
            return " " + knots.ToString("D3", CultureInfo.InvariantCulture);
        }

        private static int ToHundredths(double mach)
            => (int)Math.Round(mach * 100, MidpointRounding.AwayFromZero);

        // The panel keeps hundreds of feet only; cutting down to the Step here keeps equal displays equal.
        private static int LimitNumber(double value, CpFlightDisplayFormat format)
        {
            int number = (int)Math.Round(Clamp(value, format.Min, format.Max), MidpointRounding.AwayFromZero);
            return number / format.Step * format.Step;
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
