namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// A knob or selector that reports a number: the panel sends the command followed by the value, for example
    /// <c>V03 090</c>. The value is absolute, not a number of clicks. When a display has the same command, the knob drives
    /// that window; the bank angle selector (<c>V09</c>) has no window.
    /// </summary>
    public sealed class CpFlightEncoderInfo
    {
        /// <summary>The start of the message, before the value, for example "V03".</summary>
        public string Command { get; }

        /// <summary>The name shown to the user.</summary>
        public string Label { get; }

        /// <summary>The axis id in the joystick definition.</summary>
        public int AxisId { get; }

        /// <summary>Optional longer explanation, shown in the generated documentation.</summary>
        public string Description { get; }

        public CpFlightEncoderInfo(string command, string label, int axisId, string description = "")
        {
            Command = command;
            Label = label;
            AxisId = axisId;
            Description = description ?? string.Empty;
        }
    }
}
