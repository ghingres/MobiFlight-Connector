namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Asks for the CPFlight settings (configured panels, auto-detect switch, available models and serial ports).
    /// The backend answers with a <c>CpFlightSettingsUpdate</c> message. Sent when the CPFlight dialog opens, so the
    /// port list is fresh.
    /// </summary>
    public class CommandRequestCpFlightSettings
    {
    }
}
