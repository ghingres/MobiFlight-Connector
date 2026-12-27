namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Adds a note to the capture file of one CPFlight panel, for example "turned the NAV1 standby knob right three
    /// clicks". Sent by the Mark button of the CPFlight dialog. The note says what the owner was doing at that moment,
    /// so the traffic around it can be understood later. It takes effect at once and needs no Apply.
    /// </summary>
    public class CommandAddCpFlightCaptureMark
    {
        /// <summary>The model of the panel, as stored in its endpoint (for example "MCP737PRO").</summary>
        public string Model { get; set; }

        /// <summary>The name of the panel, as stored in its endpoint (for example "1").</summary>
        public string Name { get; set; }

        /// <summary>The note. Line breaks become spaces and very long text is cut by the capture.</summary>
        public string Text { get; set; }
    }
}
