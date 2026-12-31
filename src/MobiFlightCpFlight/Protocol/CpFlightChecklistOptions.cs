namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// The numbers the instructions of the guided checklist use, from the "Checklist" section of <c>cpflight.config.json</c>.
    /// </summary>
    public sealed class CpFlightChecklistOptions
    {
        /// <summary>The <see cref="KnobClicks"/> of a file that does not give them.</summary>
        public const int DefaultKnobClicks = 3;

        /// <summary>The <see cref="HoldSeconds"/> of a file that does not give them.</summary>
        public const int DefaultHoldSeconds = 2;

        /// <summary>How many slow clicks the owner turns a knob without end stops each way.</summary>
        public int KnobClicks { get; }

        /// <summary>How long the owner holds a button that also reports when it is let go.</summary>
        public int HoldSeconds { get; }

        public CpFlightChecklistOptions(int knobClicks = DefaultKnobClicks, int holdSeconds = DefaultHoldSeconds)
        {
            KnobClicks = knobClicks;
            HoldSeconds = holdSeconds;
        }
    }
}
