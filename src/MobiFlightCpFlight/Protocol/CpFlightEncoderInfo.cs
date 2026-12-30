namespace MobiFlightCpFlight.Protocol
{
    /// <summary>What the number in the message of an encoder means.</summary>
    public enum CpFlightEncoderKind
    {
        /// <summary>The value itself, for example the heading: <c>V03 090</c>.</summary>
        Absolute,

        /// <summary>A step to add to a value the panel does not know: <c>V101010</c> is 10 up, <c>V100010</c> is 10 down.</summary>
        Relative,

        /// <summary>
        /// Where a knob with a fixed range stands (a potentiometer): <c>WXR_AN010530</c> is 530. The panel also reports it at the
        /// start, and it is sent to the simulator again like the position of a switch.
        /// </summary>
        Position
    }

    /// <summary>
    /// A knob or selector that reports a number: the panel sends the command followed by the number. The number of an
    /// <see cref="CpFlightEncoderKind.Absolute"/> encoder is the value. When a display has the same command, the knob drives
    /// that window; the bank angle selector (<c>V09</c>) has no window. The number of a
    /// <see cref="CpFlightEncoderKind.Relative"/> encoder (the MINS and BARO knobs of an EFIS) is a direction and a step.
    /// Such a knob also has two buttons, because some simulators only take "one up" and "one down".
    /// </summary>
    public sealed class CpFlightEncoderInfo
    {
        // What the labels of the two buttons add to the label of the knob.
        private const string DecreaseSuffix = " DEC";
        private const string IncreaseSuffix = " INC";

        // What the label of the on/off button adds to the label of the knob.
        private const string OnSuffix = " ON";

        /// <summary>The start of the message, before the value, for example "V03".</summary>
        public string Command { get; }

        /// <summary>The name shown to the user.</summary>
        public string Label { get; }

        /// <summary>The axis id in the joystick definition.</summary>
        public int AxisId { get; }

        /// <summary>Optional longer explanation, shown in the generated documentation.</summary>
        public string Description { get; }

        /// <summary>Whether the panel reports the value or a step.</summary>
        public CpFlightEncoderKind Kind { get; }

        /// <summary>Relative encoders only: the number of the button that is pressed once for every step down.</summary>
        public int? DecreaseButton { get; }

        /// <summary>Relative encoders only: the number of the button that is pressed once for every step up.</summary>
        public int? IncreaseButton { get; }

        /// <summary>The label of <see cref="DecreaseButton"/>, for example "MINS DEC".</summary>
        public string DecreaseLabel => Label + DecreaseSuffix;

        /// <summary>The label of <see cref="IncreaseButton"/>, for example "MINS INC".</summary>
        public string IncreaseLabel => Label + IncreaseSuffix;

        /// <summary>
        /// Position knobs only: a number above this one means that the knob is switched off, for example 1016 of a volume knob
        /// whose range ends at 673. Null when the knob cannot be switched off.
        /// </summary>
        public int? OffAbove { get; }

        /// <summary>Position knobs with an <see cref="OffAbove"/> only: the number of the button that is pressed while the knob is on.</summary>
        public int? OnButton { get; }

        /// <summary>The label of <see cref="OnButton"/>, for example "VOL VHF 1 ON".</summary>
        public string OnLabel => Label + OnSuffix;

        public CpFlightEncoderInfo(string command, string label, int axisId, string description = "",
            CpFlightEncoderKind kind = CpFlightEncoderKind.Absolute, int? decreaseButton = null, int? increaseButton = null,
            int? offAbove = null, int? onButton = null)
        {
            Command = command;
            Label = label;
            AxisId = axisId;
            Description = description ?? string.Empty;
            Kind = kind;
            DecreaseButton = decreaseButton;
            IncreaseButton = increaseButton;
            OffAbove = offAbove;
            OnButton = onButton;
        }
    }
}
