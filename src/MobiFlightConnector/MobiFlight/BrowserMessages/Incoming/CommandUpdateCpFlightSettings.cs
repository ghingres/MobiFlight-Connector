using MobiFlightCpFlight.Session;
using System.Collections.Generic;

namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Replaces the configured CPFlight panels and the auto-detect switch. The list is the complete new list, not a change:
    /// panels missing from it are removed.
    /// </summary>
    public class CommandUpdateCpFlightSettings
    {
        /// <summary>The complete list of CPFlight endpoints (serial ports and TCP/IP addresses).</summary>
        public List<CpFlightEndpoint> Endpoints { get; set; }

        /// <summary>True to probe unknown serial ports for CPFlight panels.</summary>
        public bool AutoDetect { get; set; }
    }
}
