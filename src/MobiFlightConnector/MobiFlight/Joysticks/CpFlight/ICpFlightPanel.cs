using MobiFlightCpFlight.Session;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>A CPFlight device with a connection of its own, as the user added it in the dialog. A chained module is none.</summary>
    internal interface ICpFlightPanel
    {
        /// <summary>The entry this controller was made from (model, name, connection).</summary>
        CpFlightEndpoint Endpoint { get; }

        /// <summary>What the capture of this device is doing, or null when it is not being captured. Safe to call from any thread.</summary>
        CpFlightCaptureState GetCaptureState();

        /// <summary>Writes a note to the capture file. False when nothing is being captured or the capture has stopped.</summary>
        bool AddCaptureMark(string text);

        /// <summary>Ends the connection and makes it again. Safe to call from any thread.</summary>
        void ResetPanel();
    }
}
