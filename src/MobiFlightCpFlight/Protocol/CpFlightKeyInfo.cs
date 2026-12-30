namespace MobiFlightCpFlight.Protocol
{
    /// <summary>How a key behaves, which decides how its command is turned into a button event.</summary>
    public enum CpFlightKeyKind
    {
        /// <summary>One message per press-and-release; the panel reports it on release.</summary>
        Momentary,
        /// <summary>The "on" position of a two-position switch.</summary>
        SwitchOn,
        /// <summary>The "off" position of a two-position switch. It shares the group label of its "on" key.</summary>
        SwitchOff,
        /// <summary>
        /// One position of a selector. Every position is a button of its own: it is pressed when the selector enters the
        /// position and released when it leaves it. The positions of one selector share a group label.
        /// </summary>
        Position
    }

    /// <summary>One key (button or switch position) the panel reports with a fixed command such as <c>K021</c>.</summary>
    public sealed class CpFlightKeyInfo
    {
        /// <summary>The complete text the panel sends, for example "K021".</summary>
        public string Command { get; }

        /// <summary>
        /// The text the panel sends when the button is let go, for example "Z00021", or null for a key that only reports
        /// one message. The button is then pressed for as long as the user holds it.
        /// </summary>
        public string ReleaseCommand { get; }

        /// <summary>
        /// The number of the button in the joystick definition, or null for the "off" position of a switch, which is the
        /// release of the button of its "on" position. Saved configs refer to a button by this number.
        /// </summary>
        public int? Button { get; }

        /// <summary>The name shown to the user.</summary>
        public string Label { get; }

        public CpFlightKeyKind Kind { get; }

        /// <summary>The name of the switch or selector the position belongs to, the same on all its positions. Null for a momentary key.</summary>
        public string GroupLabel { get; }

        /// <summary>Optional longer explanation, shown in the generated documentation.</summary>
        public string Description { get; }

        /// <summary>
        /// The label of the button in the joystick definition: the name of the whole switch, the name of the selector followed
        /// by the position ("ND MODE MAP"), or the label of a momentary key.
        /// </summary>
        public string ButtonLabel => Kind == CpFlightKeyKind.Position ? $"{GroupLabel} {Label}" : GroupLabel ?? Label;

        public CpFlightKeyInfo(string command, string label, CpFlightKeyKind kind, int? button = null, string groupLabel = null,
            string description = "", string releaseCommand = null)
        {
            Command = command;
            ReleaseCommand = releaseCommand;
            Label = label;
            Kind = kind;
            Button = button;
            GroupLabel = groupLabel;
            Description = description ?? string.Empty;
        }
    }

    /// <summary>A two-position switch: the two keys of a device file that have the same group label.</summary>
    public sealed class CpFlightSwitchGroup
    {
        /// <summary>The name of the switch, for example "FD CAPT".</summary>
        public string Label { get; }

        /// <summary>The number of the button the switch has in the joystick definition.</summary>
        public int Button { get; }

        /// <summary>The command of the "on" position: a press of the button.</summary>
        public string OnCommand { get; }

        /// <summary>The command of the "off" position: the release of the button.</summary>
        public string OffCommand { get; }

        public CpFlightSwitchGroup(string label, int button, string onCommand, string offCommand)
        {
            Label = label;
            Button = button;
            OnCommand = onCommand;
            OffCommand = offCommand;
        }
    }
}
