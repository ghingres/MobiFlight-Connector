namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Asks for the guided capture checklist of a panel model. The answer is a <c>CpFlightChecklistUpdate</c> message.
    /// The CPFlight dialog sends it once per model while a panel of that model is set to capture.
    /// </summary>
    public class CommandRequestCpFlightChecklist
    {
        /// <summary>The model of the panel, for example "MCP737PRO".</summary>
        public string Model { get; set; }
    }
}
