using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace MobiFlightCpFlight.Session
{
    public enum CpFlightEndpointType
    {
        Serial,
        /// <summary>Ethernet devices (MCP737PRO2 and PRO3, CDU737PRO). Experimental: the wire protocol is not documented.</summary>
        Tcp
    }

    /// <summary>One CPFlight device the user added: a serial port now, an IP address and port later.</summary>
    public sealed class CpFlightEndpoint
    {
        public const string DefaultModel = Protocol.Mcp737elModel.ModelName;
        public const int DefaultTcpPort = 4500;

        /// <summary>How long a TCP/IP connection may take to be made (name lookup and connect together), in seconds.</summary>
        public const int DefaultConnectTimeoutSeconds = 5;

        /// <summary>The shortest connect timeout the dialog accepts, in seconds.</summary>
        public const int MinConnectTimeoutSeconds = 1;

        /// <summary>The longest connect timeout the dialog accepts, in seconds.</summary>
        public const int MaxConnectTimeoutSeconds = 60;

        /// <summary>Short unique name, part of the controller serial (JS-CPFLIGHT-MCP737EL-&lt;Name&gt;). Default "1".</summary>
        public string Name { get; set; } = "1";
        public string Model { get; set; } = DefaultModel;
        [JsonConverter(typeof(StringEnumConverter))]
        public CpFlightEndpointType Type { get; set; } = CpFlightEndpointType.Serial;
        /// <summary>Serial: the COM port, e.g. "COM5".</summary>
        public string Port { get; set; } = string.Empty;
        /// <summary>Tcp: host name or IPv4 address.</summary>
        public string Host { get; set; } = string.Empty;
        public int TcpPort { get; set; } = DefaultTcpPort;
        /// <summary>Tcp: seconds to wait for the connection before giving up. Entries stored before this existed get the default.</summary>
        public int ConnectTimeoutSeconds { get; set; } = DefaultConnectTimeoutSeconds;
        public bool Enabled { get; set; } = true;

        public const string SerialPrefix = "JS-CPFLIGHT-";

        /// <summary>The MobiFlight controller serial, fixed per endpoint so configs keep working when the COM port changes.</summary>
        [JsonIgnore]
        public string ControllerSerial => SerialPrefix + Model.ToUpperInvariant().Replace(' ', '-') + "-" + Name;

        /// <summary>Where the panel is: the COM port, or host:port. Used in log lines.</summary>
        [JsonIgnore]
        public string ConnectionText => Type == CpFlightEndpointType.Serial ? Port : $"{Host}:{TcpPort}";

        public override string ToString() => $"{Model} ({ConnectionText})";
    }

    /// <summary>The persisted list of endpoints (a JSON string in the user settings).</summary>
    public static class CpFlightEndpointList
    {
        /// <summary>Parses the stored JSON. Bad or empty text gives an empty list; entries without a name or port are skipped.</summary>
        public static List<CpFlightEndpoint> Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<CpFlightEndpoint>();

            try
            {
                var list = JsonConvert.DeserializeObject<List<CpFlightEndpoint>>(json) ?? new List<CpFlightEndpoint>();
                return list.Where(IsUsable).ToList();
            }
            catch (JsonException)
            {
                return new List<CpFlightEndpoint>();
            }
        }

        public static string Serialize(IEnumerable<CpFlightEndpoint> endpoints)
            => JsonConvert.SerializeObject(endpoints.ToList(), Formatting.None);

        /// <summary>True when a serial endpoint uses this COM port (case-insensitive).</summary>
        public static bool IsPortClaimed(IEnumerable<CpFlightEndpoint> endpoints, string portName)
            => !string.IsNullOrEmpty(portName) && endpoints.Any(e =>
                e.Type == CpFlightEndpointType.Serial &&
                string.Equals(e.Port, portName, StringComparison.OrdinalIgnoreCase));

        /// <summary>The next free name ("1", "2", ...) for a model.</summary>
        public static string NextName(IEnumerable<CpFlightEndpoint> endpoints, string model)
        {
            var used = new HashSet<string>(endpoints.Where(e => e.Model == model).Select(e => e.Name));
            for (int i = 1; ; i++)
            {
                string name = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!used.Contains(name)) return name;
            }
        }

        /// <summary>The highest TCP port number.</summary>
        public const int MaxTcpPort = 65535;

        // The name becomes part of the controller serial that configs refer to, so it is kept short and plain.
        private static readonly Regex NamePattern = new Regex(@"^[A-Za-z0-9_-]{1,16}\z");

        // Windows names serial ports COM1, COM2, ...
        private static readonly Regex SerialPortPattern = new Regex(@"^COM[0-9]{1,3}\z", RegexOptions.IgnoreCase);

        /// <summary>
        /// Checks a complete list of endpoints before it is saved, accepting any connection type for a known model.
        /// Returns one readable sentence per problem; an empty list means the endpoints can be saved.
        /// </summary>
        /// <param name="endpoints">The complete list the user wants to keep.</param>
        /// <param name="knownModels">The model names that have a device description.</param>
        public static List<string> Validate(IEnumerable<CpFlightEndpoint> endpoints, IEnumerable<string> knownModels)
        {
            var allConnections = new List<CpFlightEndpointType> { CpFlightEndpointType.Serial, CpFlightEndpointType.Tcp };
            var connectionsByModel = (knownModels ?? Enumerable.Empty<string>())
                .Distinct()
                .ToDictionary(model => model, model => (IReadOnlyList<CpFlightEndpointType>)allConnections);

            return ValidateEndpoints(endpoints, connectionsByModel);
        }

        /// <summary>
        /// Checks a complete list of endpoints before it is saved, including that each model can be connected the way
        /// the endpoint says (the EL and NG are USB only, the PRO can use USB or TCP/IP).
        /// Returns one readable sentence per problem; an empty list means the endpoints can be saved.
        /// </summary>
        /// <param name="endpoints">The complete list the user wants to keep.</param>
        /// <param name="connectionsByModel">For each known model name, the connection types the model supports.</param>
        public static List<string> Validate(IEnumerable<CpFlightEndpoint> endpoints,
            IReadOnlyDictionary<string, IReadOnlyList<CpFlightEndpointType>> connectionsByModel)
        {
            ArgumentNullException.ThrowIfNull(connectionsByModel);
            return ValidateEndpoints(endpoints, connectionsByModel);
        }

        private static List<string> ValidateEndpoints(IEnumerable<CpFlightEndpoint> endpoints,
            IReadOnlyDictionary<string, IReadOnlyList<CpFlightEndpointType>> connectionsByModel)
        {
            var problems = new List<string>();
            var seenControllerSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenConnections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var endpoint in endpoints ?? Enumerable.Empty<CpFlightEndpoint>())
            {
                if (endpoint == null)
                {
                    problems.Add("The list contains an empty entry.");
                    continue;
                }

                var label = string.IsNullOrWhiteSpace(endpoint.Name) ? "(no name)" : endpoint.Name;
                var model = endpoint.Model ?? string.Empty;
                var name = endpoint.Name ?? string.Empty;

                if (!NamePattern.IsMatch(name))
                    problems.Add($"{label}: the name must be 1 to 16 letters, digits, '-' or '_'.");

                if (!connectionsByModel.TryGetValue(model, out var allowedConnections))
                    problems.Add($"{label}: the model '{model}' is not known.");
                else if (!allowedConnections.Contains(endpoint.Type))
                    problems.Add($"{label}: the {model} cannot be connected by {DescribeConnection(endpoint.Type)}. "
                        + $"It supports {string.Join(" or ", allowedConnections.Select(DescribeConnection))} only.");

                var controllerSerial = CpFlightEndpoint.SerialPrefix + model.ToUpperInvariant().Replace(' ', '-') + "-" + name;
                if (!seenControllerSerials.Add(controllerSerial))
                    problems.Add($"{label}: another {model} panel already uses this name.");

                var connection = ValidateConnection(endpoint, label, problems);
                if (connection != null && !seenConnections.Add(connection))
                    problems.Add($"{label}: another panel already uses {connection}.");
            }

            return problems;
        }

        private static string DescribeConnection(CpFlightEndpointType connection)
            => connection == CpFlightEndpointType.Tcp ? "TCP/IP" : "USB";

        /// <summary>Checks the port or the address of one endpoint; returns a key for the duplicate check, or null when it is not valid.</summary>
        private static string ValidateConnection(CpFlightEndpoint endpoint, string label, List<string> problems)
        {
            if (endpoint.Type == CpFlightEndpointType.Serial)
            {
                var port = (endpoint.Port ?? string.Empty).Trim();
                if (!SerialPortPattern.IsMatch(port))
                {
                    problems.Add($"{label}: the serial port must look like COM5.");
                    return null;
                }

                return port.ToUpperInvariant();
            }

            var host = (endpoint.Host ?? string.Empty).Trim();
            var hostIsUsable = host.Length > 0 && !host.Any(char.IsWhiteSpace);
            var portIsUsable = endpoint.TcpPort >= 1 && endpoint.TcpPort <= MaxTcpPort;

            if (!hostIsUsable) problems.Add($"{label}: enter the host name or IP address.");
            if (!portIsUsable) problems.Add($"{label}: the TCP port must be between 1 and {MaxTcpPort}.");
            if (endpoint.ConnectTimeoutSeconds < CpFlightEndpoint.MinConnectTimeoutSeconds ||
                endpoint.ConnectTimeoutSeconds > CpFlightEndpoint.MaxConnectTimeoutSeconds)
                problems.Add($"{label}: the connect timeout must be between {CpFlightEndpoint.MinConnectTimeoutSeconds} and " +
                             $"{CpFlightEndpoint.MaxConnectTimeoutSeconds} seconds.");

            return hostIsUsable && portIsUsable ? $"{host}:{endpoint.TcpPort}" : null;
        }

        private static bool IsUsable(CpFlightEndpoint e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.Model)) return false;
            return e.Type == CpFlightEndpointType.Serial
                ? !string.IsNullOrWhiteSpace(e.Port)
                : !string.IsNullOrWhiteSpace(e.Host);
        }
    }
}
