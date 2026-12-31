using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>Makes the transport for an endpoint, the same way for every kind of CPFlight device.</summary>
    internal static class CpFlightTransportFactory
    {
        /// <summary>
        /// The serial port or the TCP/IP connection the endpoint describes. When the endpoint asks for a capture, the
        /// connection is wrapped so its traffic is also written to a capture file.
        /// </summary>
        public static ICpFlightTransport Create(JoystickDefinition definition, CpFlightEndpoint endpoint)
        {
            ArgumentNullException.ThrowIfNull(endpoint);

            var baudRate = CpFlightFamilyCatalog.FindModel(endpoint.Model)?.BaudRate ?? CpFlightFamilyModel.DefaultBaudRate;
            ICpFlightTransport transport = endpoint.Type == CpFlightEndpointType.Serial
                ? new CpFlightSerialTransport(
                    endpoint.Port,
                    text => Log.Instance.log($"{NameOf(definition, endpoint)} ({endpoint.ConnectionText}): {text}", LogSeverity.Debug),
                    baudRate,
                    CpFlightDeviceCatalog.Find(endpoint.Model)?.Timing)
                : new CpFlightTcpTransport(
                    endpoint.Host,
                    endpoint.TcpPort,
                    TimeSpan.FromSeconds(endpoint.ConnectTimeoutSeconds),
                    text => Log.Instance.log($"{NameOf(definition, endpoint)} ({endpoint.ConnectionText}): {text}", LogSeverity.Info));

            return endpoint.CaptureTraffic ? WrapForCapture(definition, endpoint, transport, baudRate) : transport;
        }

        /// <summary>
        /// Starts a capture file for the panel and wraps the transport so everything it sends and receives is copied to
        /// it. A capture that cannot be started is logged and the panel runs without it.
        /// </summary>
        private static ICpFlightTransport WrapForCapture(JoystickDefinition definition, CpFlightEndpoint endpoint, ICpFlightTransport transport, int baudRate)
        {
            try
            {
                var logName = $"{NameOf(definition, endpoint)} ({endpoint.ConnectionText})";
                var capture = new CpFlightCaptureWriter(
                    CpFlightCaptureWriter.DefaultFolder,
                    () => DateTime.UtcNow,
                    text => Log.Instance.log($"{logName}: {text}", LogSeverity.Info));

                // The header names the way the panel is connected, never the COM port, host or address.
                var connection = endpoint.Type == CpFlightEndpointType.Serial ? $"serial, {baudRate} baud" : "TCP/IP";
                var version = typeof(CpFlightTransportFactory).Assembly.GetName().Version?.ToString() ?? "unknown version";

                if (!capture.Open(endpoint.Model, connection, version, endpoint.Name)) return transport;

                return CpFlightCapturingTransport.Wrap(transport, capture);
            }
            catch (Exception ex)
            {
                Log.Instance.log($"{NameOf(definition, endpoint)}: the capture of {endpoint.ConnectionText} could not be set up and is off ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Warn);
                return transport;
            }
        }

        private static string NameOf(JoystickDefinition definition, CpFlightEndpoint endpoint)
            => definition?.InstanceName ?? CpFlightJoystickInfo.InstanceNameFor(endpoint.Model);
    }
}
