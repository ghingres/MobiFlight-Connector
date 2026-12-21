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

        /// <summary>Stores the endpoints and the auto-detect switch together, so a failed save cannot leave only half of them changed.</summary>
        public static void Save(IEnumerable<CpFlightEndpoint> endpoints, bool autoDetect)
        {
            Properties.Settings.Default.CpFlightEndpoints = CpFlightEndpointList.Serialize(endpoints);
            Properties.Settings.Default.CpFlightAutoDetect = autoDetect;
            Properties.Settings.Default.Save();
        }

        /// <summary>True when the port belongs to a configured CPFlight device; MobiFlight must not treat it as an Arduino.</summary>
        public static bool IsPortClaimed(string portName)
            => CpFlightEndpointList.IsPortClaimed(LoadEndpoints(), portName);

        /// <summary>
        /// The enabled endpoints (serial or TCP/IP) whose model has a device description and supports the connection, so
        /// they can be connected as a CPFlight controller (MCP737EL, MCP737NG or MCP737PRO).
        /// </summary>
        public static IEnumerable<CpFlightEndpoint> GetConnectableEndpoints()
            => LoadEndpoints().Where(e => e.Enabled && GetBlockingReason(e) == null);

        /// <summary>The enabled endpoints that are not connected, each with the reason, for the log. Disabled endpoints are left out on purpose.</summary>
        public static IEnumerable<(CpFlightEndpoint Endpoint, string Reason)> GetSkippedEndpoints()
            => LoadEndpoints()
                .Where(e => e.Enabled)
                .Select(e => (Endpoint: e, Reason: GetBlockingReason(e)))
                .Where(skipped => skipped.Reason != null);

        // Null means nothing stops the endpoint from being connected.
        private static string GetBlockingReason(CpFlightEndpoint endpoint)
        {
            var description = MobiFlightCpFlight.Protocol.CpFlightDeviceCatalog.Find(endpoint.Model);
            if (description == null)
                return $"there is no device description for the model {endpoint.Model}.";

            // The EL and NG are USB only, so an old or hand-edited TCP/IP entry for them is skipped with this reason.
            if (!description.SupportsConnection(endpoint.Type))
                return $"the {endpoint.Model} cannot be connected by {(endpoint.Type == CpFlightEndpointType.Tcp ? "TCP/IP" : "USB")}.";

            return null;
        }
    }
}
