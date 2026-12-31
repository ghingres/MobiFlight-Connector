namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Asks for the guided capture checklist of a panel model, or of a module chained to it. The answer is a <c>CpFlightChecklistUpdate</c> message.
    /// The CPFlight dialog sends it once per model while a panel of that model is set to capture, and once per connected module.
    /// </summary>
    public class CommandRequestCpFlightChecklist
    {
        /// <summary>The model of the panel, for example "MCP737PRO".</summary>
        public string Model { get; set; }

        /// <summary>The id of the module chained to the panel, for example "EFI1"; null or empty for the panel itself.</summary>
        public string ModuleId { get; set; }
    }
}
