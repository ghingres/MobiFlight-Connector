using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// Opt-in detection of an MCP737 panel (EL, NG or PRO, whichever has a device description) on an FTDI serial port that MobiFlight found no MobiFlight firmware on.
    /// MobiFlight calls <see cref="TryDetect"/> after its own check, so Arduino boards are never touched.
    /// The CPFlight panel uses a generic FTDI chip (0403:6001), so a match on the ids alone proves nothing: the panel
    /// itself has to answer the probe.
    /// </summary>
    internal static class CpFlightAutoDetector
    {
        private static readonly Regex FtdiDefault = new(@"VID_0403[&+]PID_6001", RegexOptions.IgnoreCase);
        private static readonly Lock Gate = new();

        /// <summary>Raised when a panel was recognised and added to the endpoint list.</summary>
        public static event EventHandler<CpFlightEndpoint> EndpointDetected;

        public static bool IsCandidate(string hardwareId)
            => !string.IsNullOrEmpty(hardwareId) && FtdiDefault.IsMatch(hardwareId);

        /// <summary>
        /// Probes the port. When a supported panel answers, adds it to the endpoint list and raises
        /// <see cref="EndpointDetected"/>. Returns the endpoint, or null when the port is not a supported panel.
        /// Never throws: MobiFlight calls this while it scans the ports for its own boards, and a failure here must not
        /// stop that scan, so any error is logged and the port is reported as "not a CPFlight panel".
        /// </summary>
        public static CpFlightEndpoint TryDetect(string portName, Func<string, ICpFlightTransport> transportFactory = null)
        {
            try
            {
                return Detect(portName, transportFactory);
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight auto-detect: probing {portName} failed ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Error);
                return null;
            }
        }

        private static CpFlightEndpoint Detect(string portName, Func<string, ICpFlightTransport> transportFactory)
        {
            var factory = transportFactory
                ?? (name => new CpFlightSerialTransport(
                    name,
                    text => Log.Instance.log($"CPFlight auto-detect: {name}: {text}", LogSeverity.Debug)));

            Log.Instance.log($"CPFlight auto-detect: probing {portName}.", LogSeverity.Info);
            CpFlightProbeResult result;
            using (var transport = factory(portName))
            {
                result = CpFlightProbe.Run(transport, isSupportedModel: model => CpFlightDeviceCatalog.Find(model) is not null);
            }

            switch (result.Outcome)
            {
                case CpFlightProbeOutcome.Recognized:
                    return AddEndpoint(portName, result);

                case CpFlightProbeOutcome.OtherModel:
                    Log.Instance.log($"CPFlight auto-detect: {portName} is a CPFlight {result.Model}, which is not supported yet.", LogSeverity.Info);
                    return null;

                case CpFlightProbeOutcome.PortUnavailable:
                    Log.Instance.log($"CPFlight auto-detect: {portName} could not be probed: {result.Message}", LogSeverity.Debug);
                    return null;

                default:
                    Log.Instance.log($"CPFlight auto-detect: {portName} is not a CPFlight panel. {result.Message}", LogSeverity.Info);
                    return null;
            }
        }

        private static CpFlightEndpoint AddEndpoint(string portName, CpFlightProbeResult result)
        {
            CpFlightEndpoint endpoint;
            lock (Gate)
            {
                var endpoints = CpFlightSettings.LoadEndpoints();
                if (CpFlightEndpointList.IsPortClaimed(endpoints, portName)) return null;

                endpoint = new CpFlightEndpoint
                {
                    Model = result.Model,
                    Name = CpFlightEndpointList.NextName(endpoints, result.Model),
                    Port = portName
                };
                endpoints.Add(endpoint);
                CpFlightSettings.SaveEndpoints(endpoints);
            }

            Log.Instance.log($"CPFlight auto-detect: found {result.Model} (firmware {result.Firmware}) on {portName}.", LogSeverity.Info);

            // The panel is already stored, so a failing subscriber must not hide it from the caller: the port has to
            // be left alone by MobiFlight's own board detection either way.
            try
            {
                EndpointDetected?.Invoke(null, endpoint);
            }
            catch (Exception ex)
            {
                Log.Instance.log(
                    $"CPFlight auto-detect: {endpoint} was saved, but connecting it failed ({ex.GetType().Name}: {ex.Message}). " +
                    "It is connected the next time MobiFlight starts.",
                    LogSeverity.Error);
            }

            return endpoint;
        }
    }
}
