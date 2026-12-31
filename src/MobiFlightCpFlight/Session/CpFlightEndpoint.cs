using System;
using System.Collections.Generic;
using System.ComponentModel;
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
        /// <summary>
        /// The model of a new panel, and of a stored one that names none: the DefaultModel of <c>cpflight.config.json</c>.
        /// </summary>
        public static string DefaultModel => Protocol.CpFlightFamilyCatalog.DefaultModel;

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

        /// <summary>
        /// For a model with sides (an Ethernet CDU): the Id of the side it is used on, for example "FO". Empty means the first
        /// side of the device file, and is not written to the stored settings.
        /// </summary>
        [DefaultValue("")]
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public string Side { get; set; } = string.Empty;

        /// <summary>
        /// When true, everything this panel and MobiFlight say to each other is also written to a capture file (see
        /// <see cref="CpFlightCaptureWriter"/>), so the owner of a device the developers do not have can send in what
        /// it does. Off by default, and not written to the stored settings while it is off.
        /// </summary>
        [DefaultValue(false)]
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool CaptureTraffic { get; set; }

        public const string SerialPrefix = "JS-CPFLIGHT-";

        /// <summary>The MobiFlight controller serial, fixed per endpoint so configs keep working when the COM port changes.</summary>
        [JsonIgnore]
        public string ControllerSerial => ControllerSerialFor(Model, Name);

        /// <summary>
        /// The controller serial for a model and a panel name. It is the one place that builds it, because MobiFlight
        /// finds the controller (and the configs bound to it) by this text, so it must never be written two ways.
        /// </summary>
        public static string ControllerSerialFor(string model, string name)
            => SerialPrefix + (model ?? string.Empty).ToUpperInvariant().Replace(' ', '-') + "-" + name;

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
            TryParse(json, out var endpoints, out _);
            return endpoints;
        }

        /// <summary>
        /// Parses the stored JSON and says whether the text could be read. Empty text is valid and means "no panels". Text
        /// that is not a list of panels gives an empty list and false, so the caller can tell a damaged setting from an
        /// empty one and report it instead of letting the next save overwrite it unnoticed.
        /// </summary>
        /// <param name="json">The stored text.</param>
        /// <param name="endpoints">The usable panels; empty when nothing could be read. Never null.</param>
        /// <param name="error">What was wrong with the text; empty when it could be read.</param>
        public static bool TryParse(string json, out List<CpFlightEndpoint> endpoints, out string error)
        {
            endpoints = [];
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(json)) return true;

            try
            {
                var list = JsonConvert.DeserializeObject<List<CpFlightEndpoint>>(json) ?? new List<CpFlightEndpoint>();
                endpoints = list.Where(IsUsable).ToList();
                return true;
            }
            catch (JsonException ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static string Serialize(IEnumerable<CpFlightEndpoint> endpoints)
            => JsonConvert.SerializeObject(endpoints.ToList(), Formatting.None);

        /// <summary>True when a serial endpoint uses this COM port (case-insensitive).</summary>
        public static bool IsPortClaimed(IEnumerable<CpFlightEndpoint> endpoints, string portName)
        {
            ArgumentNullException.ThrowIfNull(endpoints);

            return !string.IsNullOrEmpty(portName) && endpoints.Any(e =>
                e.Type == CpFlightEndpointType.Serial &&
                string.Equals(e.Port, portName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The next free name ("1", "2", ...) for a model.</summary>
        public static string NextName(IEnumerable<CpFlightEndpoint> endpoints, string model)
        {
            ArgumentNullException.ThrowIfNull(endpoints);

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
        /// Checks a complete list of endpoints before it is saved, including that each model can be connected the way
        /// the endpoint says (the EL and NG are USB only, the PRO can use USB or TCP/IP).
        /// Returns one problem per fault; an empty list means the endpoints can be saved.
        /// </summary>
        /// <param name="endpoints">The complete list the user wants to keep.</param>
        /// <param name="connectionsByModel">For each known model name, the connection types the model supports.</param>
        /// <param name="sidesByModel">For each model with sides, their Ids; null when no model has any.</param>
        public static List<CpFlightProblem> Validate(IEnumerable<CpFlightEndpoint> endpoints,
            IReadOnlyDictionary<string, IReadOnlyList<CpFlightEndpointType>> connectionsByModel,
            IReadOnlyDictionary<string, IReadOnlyList<string>> sidesByModel = null)
        {
            ArgumentNullException.ThrowIfNull(connectionsByModel);

            List<CpFlightProblem> problems = [];
            var seenControllerSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenConnections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var endpoint in endpoints ?? Enumerable.Empty<CpFlightEndpoint>())
            {
                if (endpoint is null)
                {
                    problems.Add(new CpFlightProblem(CpFlightProblemCode.EntryEmpty));
                    continue;
                }

                var model = endpoint.Model ?? string.Empty;
                var name = endpoint.Name ?? string.Empty;

                if (!NamePattern.IsMatch(name))
                    problems.Add(new CpFlightProblem(CpFlightProblemCode.NameInvalid, name));

                if (!connectionsByModel.TryGetValue(model, out var allowedConnections))
                    problems.Add(new CpFlightProblem(CpFlightProblemCode.ModelUnknown, name));
                else if (!allowedConnections.Contains(endpoint.Type))
                    problems.Add(new CpFlightProblem(CpFlightProblemCode.ConnectionNotSupported, name));

                // No side is fine: it means the first one.
                if (!string.IsNullOrEmpty(endpoint.Side) &&
                    !(sidesByModel is not null && sidesByModel.TryGetValue(model, out var sides) && sides.Contains(endpoint.Side)))
                    problems.Add(new CpFlightProblem(CpFlightProblemCode.SideInvalid, name));

                if (!seenControllerSerials.Add(CpFlightEndpoint.ControllerSerialFor(model, name)))
                    problems.Add(new CpFlightProblem(CpFlightProblemCode.NameInUse, name));

                var connection = ValidateConnection(endpoint, name, problems);
                if (connection is not null && !seenConnections.Add(connection))
                    problems.Add(new CpFlightProblem(CpFlightProblemCode.ConnectionInUse, name));
            }

            return problems;
        }

        /// <summary>Checks the port or the address of one endpoint; returns a key for the duplicate check, or null when it is not valid.</summary>
        private static string ValidateConnection(CpFlightEndpoint endpoint, string name, List<CpFlightProblem> problems)
        {
            if (endpoint.Type == CpFlightEndpointType.Serial)
            {
                var port = (endpoint.Port ?? string.Empty).Trim();
                if (!SerialPortPattern.IsMatch(port))
                {
                    problems.Add(new CpFlightProblem(CpFlightProblemCode.PortInvalid, name));
                    return null;
                }

                return port.ToUpperInvariant();
            }

            var host = (endpoint.Host ?? string.Empty).Trim();
            var hostIsUsable = host.Length > 0 && !host.Any(char.IsWhiteSpace);
            var portIsUsable = endpoint.TcpPort >= 1 && endpoint.TcpPort <= MaxTcpPort;

            if (!hostIsUsable) problems.Add(new CpFlightProblem(CpFlightProblemCode.HostMissing, name));
            if (!portIsUsable) problems.Add(new CpFlightProblem(CpFlightProblemCode.TcpPortInvalid, name));
            if (endpoint.ConnectTimeoutSeconds < CpFlightEndpoint.MinConnectTimeoutSeconds ||
                endpoint.ConnectTimeoutSeconds > CpFlightEndpoint.MaxConnectTimeoutSeconds)
                problems.Add(new CpFlightProblem(CpFlightProblemCode.TimeoutInvalid, name));

            return hostIsUsable && portIsUsable ? $"{host}:{endpoint.TcpPort}" : null;
        }

        private static bool IsUsable(CpFlightEndpoint e)
        {
            if (e is null || string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.Model)) return false;
            return e.Type == CpFlightEndpointType.Serial
                ? !string.IsNullOrWhiteSpace(e.Port)
                : !string.IsNullOrWhiteSpace(e.Host);
        }
    }
}
