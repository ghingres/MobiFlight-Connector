namespace MobiFlight.BrowserMessages.Outgoing
{
    /// <summary>
    /// The answer to a request to switch an output for the guided output test. <see cref="Result"/> is "Ok" when the
    /// command was sent; "ConfigRunning" (a config or the test mode is running), "NoPanel", "NotReady" (the panel has not
    /// finished its start-up) or "NotAllowed" (not a plain LED of the device file) when it was refused.
    /// </summary>
    internal class CpFlightOutputTestResult
    {
        public string Model { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>The id of the module the request was for; empty for the panel itself.</summary>
        public string ModuleId { get; set; } = string.Empty;

        public string OutputId { get; set; } = string.Empty;

        public string Result { get; set; } = string.Empty;
    }
}
