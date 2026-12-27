namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Asks the backend which CPFlight panels are capturing right now. The answer is a CpFlightCaptureUpdate message.
    /// The CPFlight dialog sends it while it is open, so the indicator follows a panel that connects late or whose
    /// capture stopped. Unlike CommandRequestCpFlightSettings it does not list the serial ports, so it is cheap.
    /// </summary>
    public class CommandRequestCpFlightCaptures
    {
    }
}
