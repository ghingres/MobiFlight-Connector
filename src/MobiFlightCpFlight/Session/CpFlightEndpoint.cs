using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace MobiFlightCpFlight.Session
{
    public enum CpFlightEndpointType
    {
        Serial,
        /// <summary>Ethernet devices (CDU737PRO, MCP737PRO3). Stored for later; not connected yet.</summary>
        Tcp
    }

    /// <summary>One CPFlight device the user added: a serial port now, an IP address and port later.</summary>
    public sealed class CpFlightEndpoint
    {
        public const string DefaultModel = Protocol.Mcp737elModel.ModelName;
        public const int DefaultTcpPort = 4500;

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
        public bool Enabled { get; set; } = true;

        public const string SerialPrefix = "JS-CPFLIGHT-";

        /// <summary>The MobiFlight controller serial, fixed per endpoint so configs keep working when the COM port changes.</summary>
        [JsonIgnore]
        public string ControllerSerial => SerialPrefix + Model.ToUpperInvariant().Replace(' ', '-') + "-" + Name;

        public override string ToString()
            => Type == CpFlightEndpointType.Serial ? $"{Model} ({Port})" : $"{Model} ({Host}:{TcpPort})";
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

        private static bool IsUsable(CpFlightEndpoint e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.Model)) return false;
            return e.Type == CpFlightEndpointType.Serial
                ? !string.IsNullOrWhiteSpace(e.Port)
                : !string.IsNullOrWhiteSpace(e.Host);
        }
    }
}
