using System;
using System.Globalization;
using System.Text;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>LED action codes (confirmed on MCP737EL firmware 116). Valid actions depend on the LED.</summary>
    public enum CpFlightLedAction
    {
        Disengage = 0,    // LED 97 only: software A/T disengage
        On = 1,
        AlternateOn = 10, // LED 55: switch speed window to Mach
        Off = 11,         // also "alternate off" on LED 55
        Special = 21,     // LED 96 only: flashing 'B' before the speed (action 1 on LED 96 = flashing 'A')
        BlinkOff = 31     // LED 96: removes the letter
    }

    /// <summary>Wire format of the MCP737EL (38400 8N1). Pure functions; no I/O.</summary>
    public static class CpFlightMcp737Protocol
    {
        public const int BaudRate = 38400;
        public const string QueryCommand = "Q001"; // never send again once the panel has answered
        public const string EndCommand = "K999";   // resets the panel (all displays and LEDs dark)

        /// <summary>The panel's stale-session marker: sent before KCPF when a new Q001 meets an old session. Never a knob report.</summary>
        public const string StaleSessionMarker = "V01 004";

        /// <summary>Battery command component (cold and dark). Only acts when the panel's own "bAt" setting is On.</summary>
        public const int BatteryLed = 95;

        /// <summary>Q001 and K999 are followed by NUL, as in the vendor's test tool.</summary>
        public static byte[] ControlToWire(string command) => Encoding.ASCII.GetBytes(command + "\0");

        /// <summary>L and V commands go out without a terminator (the panel parses them by length).</summary>
        public static byte[] CommandToWire(string command) => Encoding.ASCII.GetBytes(command);

        public static string Display(int index, string payload)
            => "V" + index.ToString("D2", CultureInfo.InvariantCulture) + payload;

        /// <summary>"L" + 2-digit action + 2-digit LED, e.g. L0121. Other widths do not work.</summary>
        public static string Led(CpFlightLedAction action, int ledId)
            => "L" + ((int)action).ToString("D2", CultureInfo.InvariantCulture)
                   + ledId.ToString("D2", CultureInfo.InvariantCulture);

        /// <summary>
        /// "X" + 2-digit action + 2-digit window, for example X1102 (speed window on) or X1005 (V/S window off).
        /// Action 11 shows a window and action 10 blanks it; the window keeps its value and knob while blank.
        /// Only the speed (02) and V/S (05) windows can be blanked.
        /// </summary>
        public static string Window(bool visible, int windowComponent)
            => "X" + (visible ? "11" : "10") + windowComponent.ToString("D2", CultureInfo.InvariantCulture);

        /// <summary>Parses one panel message (already split on NUL). Never throws.</summary>
        public static CpFlightMessage Parse(string line)
        {
            string raw = (line ?? string.Empty).Trim();
            var msg = new CpFlightMessage { Kind = CpFlightMessageKind.Unknown, Raw = raw };
            if (raw.Length == 0) return msg;

            // Order matters: "KCPF" must not be taken for a key message.
            if (raw == "KCPF")
            {
                msg.Kind = CpFlightMessageKind.Hello;
                return msg;
            }

            if (raw.StartsWith("CHIAVE", StringComparison.Ordinal))
            {
                msg.Kind = CpFlightMessageKind.Serial;
                msg.Payload = raw.Substring(6);
                return msg;
            }

            if (raw.StartsWith("MOD", StringComparison.Ordinal))
            {
                msg.Kind = CpFlightMessageKind.Manifest;
                msg.Payload = raw.StartsWith("MOD485", StringComparison.Ordinal) ? raw.Substring(6) : raw.Substring(3);
                return msg;
            }

            if (raw.StartsWith("CP", StringComparison.Ordinal))
            {
                string rest = raw.Substring(2);
                msg.Kind = CpFlightMessageKind.Model;
                if (rest.Length > 3 && IsAllDigits(rest, rest.Length - 3))
                {
                    msg.Payload = rest.Substring(0, rest.Length - 3);
                    msg.Firmware = rest.Substring(rest.Length - 3);
                }
                else
                {
                    msg.Payload = rest;
                }
                return msg;
            }

            if (TryParseOffsetValue(raw, msg)) return msg;

            int id;
            if (raw.Length == 4 && raw[0] == 'K' &&
                int.TryParse(raw.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out id))
            {
                msg.Kind = CpFlightMessageKind.Key;
                msg.Id = id;
                return msg;
            }

            if (raw.Length >= 3 && raw[0] == 'V' &&
                int.TryParse(raw.Substring(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out id))
            {
                msg.Kind = CpFlightMessageKind.DisplayValue;
                msg.Id = id;
                msg.Payload = raw.Substring(3).Trim();
                return msg;
            }

            return msg;
        }

        /// <summary>
        /// Reads an offset message: "E0", the offset as four hex digits, the size in bytes as one digit (1, 2 or 4) and
        /// the value as a decimal number, for example E0035025152 (offset 0350, 2 bytes, value 5152, which is the BCD
        /// frequency 114.20). Anything else that starts with E0 is not an offset message. Never throws.
        /// </summary>
        private static bool TryParseOffsetValue(string raw, CpFlightMessage msg)
        {
            const int HeaderLength = 7; // "E0" + 4 hex digits + 1 size digit
            if (raw.Length <= HeaderLength || !raw.StartsWith("E0", StringComparison.Ordinal)) return false;

            if (!int.TryParse(raw.AsSpan(2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int offset)) return false;

            int size = raw[6] - '0';
            if (size != 1 && size != 2 && size != 4) return false;

            if (!long.TryParse(raw.AsSpan(HeaderLength), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long rawValue)) return false;

            msg.Kind = CpFlightMessageKind.OffsetValue;
            msg.Offset = offset;
            msg.Size = size;
            msg.RawValue = rawValue;
            return true;
        }

        /// <summary>
        /// Value reported for a display: V02 reports Mach as ".78" (0.78), V05 as "+1500" / "-0050".
        /// Returns false for text that is not a number.
        /// </summary>
        public static bool TryParseDisplayValue(int index, string payload, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(payload)) return false;
            string p = payload.Trim();
            if (index == 2 && p.StartsWith(".", StringComparison.Ordinal))
            {
                if (!int.TryParse(p.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int hundredths))
                    return false;
                value = hundredths / 100.0;
                return true;
            }

            if (!int.TryParse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int whole))
                return false;
            value = whole;
            return true;
        }

        private static bool IsAllDigits(string s, int from)
        {
            for (int i = from; i < s.Length; i++)
                if (s[i] < '0' || s[i] > '9') return false;
            return true;
        }
    }
}
