using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>The CPFlight endpoints and the auto-detect switch, as stored in the user settings.</summary>
    internal static class CpFlightSettings
    {
        public static bool AutoDetect => Properties.Settings.Default.CpFlightAutoDetect;

        // The damaged text that was last reported, so the log gets one entry for it and not one for every read.
        private static string lastReportedDamagedText;

        /// <summary>
        /// The stored panels. A damaged setting gives an empty list and is written to the log together with its text,
        /// because the next save from the dialog replaces it and the text would otherwise be lost.
        /// </summary>
        public static List<CpFlightEndpoint> LoadEndpoints()
        {
            var storedText = Properties.Settings.Default.CpFlightEndpoints;
            if (CpFlightEndpointList.TryParse(storedText, out var endpoints, out var error)) return endpoints;

            if (!string.Equals(lastReportedDamagedText, storedText, StringComparison.Ordinal))
            {
                lastReportedDamagedText = storedText;
                Log.Instance.log(
                    $"The stored CPFlight panel list could not be read and is treated as empty ({error}). " +
                    $"Saving the CPFlight settings dialog replaces it. The stored text was: {storedText}",
                    LogSeverity.Error);
            }

            return endpoints;
        }

        public static void SaveEndpoints(IEnumerable<CpFlightEndpoint> endpoints)
        {
            ArgumentNullException.ThrowIfNull(endpoints);

            Properties.Settings.Default.CpFlightEndpoints = CpFlightEndpointList.Serialize(endpoints);
            Properties.Settings.Default.Save();
        }

        /// <summary>Stores the endpoints and the auto-detect switch together, so a failed save cannot leave only half of them changed.</summary>
        public static void Save(IEnumerable<CpFlightEndpoint> endpoints, bool autoDetect)
        {
            ArgumentNullException.ThrowIfNull(endpoints);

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
            => LoadEndpoints().Where(e => e.Enabled && GetBlockingReason(e) is null);

        /// <summary>The enabled endpoints that are not connected, each with the reason, for the log. Disabled endpoints are left out on purpose.</summary>
        public static IEnumerable<(CpFlightEndpoint Endpoint, string Reason)> GetSkippedEndpoints()
            => LoadEndpoints()
                .Where(e => e.Enabled)
                .Select(e => (Endpoint: e, Reason: GetBlockingReason(e)))
                .Where(skipped => skipped.Reason is not null);

        // Null means nothing stops the endpoint from being connected.
        private static string GetBlockingReason(CpFlightEndpoint endpoint)
        {
            var description = MobiFlightCpFlight.Protocol.CpFlightDeviceCatalog.Find(endpoint.Model);
            if (description is null)
                return $"there is no device description for the model {endpoint.Model}.";

            // The EL and NG are USB only, so an old or hand-edited TCP/IP entry for them is skipped with this reason.
            if (!description.SupportsConnection(endpoint.Type))
                return $"the {endpoint.Model} cannot be connected by {(endpoint.Type == CpFlightEndpointType.Tcp ? "TCP/IP" : "USB")}.";

            if (MobiFlightCpFlight.Protocol.CpFlightDeviceCatalog.Find(endpoint.Model, endpoint.Side) is null)
                return $"the {endpoint.Model} has no side '{endpoint.Side}'.";

            return null;
        }
    }
}
