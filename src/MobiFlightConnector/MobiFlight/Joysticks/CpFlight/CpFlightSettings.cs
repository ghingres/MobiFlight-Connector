using MobiFlightCpFlight.Session;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>The CPFlight endpoints and the auto-detect switch, as stored in the user settings.</summary>
    internal static class CpFlightSettings
    {
        public static bool AutoDetect => Properties.Settings.Default.CpFlightAutoDetect;

        public static List<CpFlightEndpoint> LoadEndpoints()
            => CpFlightEndpointList.Parse(Properties.Settings.Default.CpFlightEndpoints);

        public static void SaveEndpoints(IEnumerable<CpFlightEndpoint> endpoints)
        {
            Properties.Settings.Default.CpFlightEndpoints = CpFlightEndpointList.Serialize(endpoints);
            Properties.Settings.Default.Save();
        }

        /// <summary>True when the port belongs to a configured CPFlight device; MobiFlight must not treat it as an Arduino.</summary>
        public static bool IsPortClaimed(string portName)
            => CpFlightEndpointList.IsPortClaimed(LoadEndpoints(), portName);

        /// <summary>The serial endpoints that can be connected as an MCP737EL controller.</summary>
        public static IEnumerable<CpFlightEndpoint> GetConnectableEndpoints()
            => LoadEndpoints().Where(e =>
                e.Enabled &&
                e.Type == CpFlightEndpointType.Serial &&
                e.Model == MobiFlightCpFlight.Protocol.Mcp737elModel.ModelName);
    }
}
