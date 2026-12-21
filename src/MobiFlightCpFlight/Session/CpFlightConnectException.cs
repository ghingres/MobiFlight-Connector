using System;

namespace MobiFlightCpFlight.Session
{
    /// <summary>The stage of a TCP/IP connection that failed, so the log can say where to look.</summary>
    public enum CpFlightConnectStage
    {
        /// <summary>The host name could not be turned into an IP address.</summary>
        Resolve,

        /// <summary>The address was found, but no connection to the port was made.</summary>
        Connect
    }

    /// <summary>
    /// A TCP/IP connection could not be made. The message is a complete sentence for the log: what failed and what the
    /// user can check.
    /// </summary>
    public sealed class CpFlightConnectException : Exception
    {
        public CpFlightConnectStage Stage { get; }

        public CpFlightConnectException(CpFlightConnectStage stage, string message, Exception inner = null)
            : base(message, inner)
        {
            Stage = stage;
        }
    }
}
