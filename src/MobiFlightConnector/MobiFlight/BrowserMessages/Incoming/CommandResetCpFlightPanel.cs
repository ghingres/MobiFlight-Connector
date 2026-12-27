namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Resets one CPFlight panel: its session is ended (K999) and started again, which switches off every LED the
    /// firmware does not drive itself. The rest of MobiFlight keeps running. Sent by the Reset panel button of the dialog.
    /// </summary>
    public class CommandResetCpFlightPanel
    {
        /// <summary>The model of the panel, as stored in its endpoint.</summary>
        public string Model { get; set; }

        /// <summary>The name of the panel, as stored in its endpoint.</summary>
        public string Name { get; set; }
    }
}
