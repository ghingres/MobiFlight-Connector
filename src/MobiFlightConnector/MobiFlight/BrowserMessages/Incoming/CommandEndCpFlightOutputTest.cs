namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Ends the guided output test of a CPFlight panel: every LED the test switched goes back to what the config wanted
    /// before (off when it wanted nothing). Sent when the test finishes, is stopped, or the dialog closes.
    /// </summary>
    public class CommandEndCpFlightOutputTest
    {
        /// <summary>The model of the panel, as stored in its endpoint.</summary>
        public string Model { get; set; }

        /// <summary>The name of the panel, as stored in its endpoint.</summary>
        public string Name { get; set; }
    }
}
