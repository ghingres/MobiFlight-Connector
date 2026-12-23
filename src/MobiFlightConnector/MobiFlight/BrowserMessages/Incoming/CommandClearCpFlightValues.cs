namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Asks the backend to forget the values that the CPFlight panels reported at their offsets (radio frequencies and
    /// so on). Sent by the "Clear stored values" button of the CPFlight dialog. It takes effect at once and does not
    /// restart anything: the panels send a new value whenever one changes.
    /// </summary>
    public class CommandClearCpFlightValues
    {
    }
}
