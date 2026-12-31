using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>What a model suggests for a new TCP/IP connection. Both values are only suggestions.</summary>
    public sealed class CpFlightTcpDefaults
    {
        /// <summary>The address the device has out of the box; empty when it gets its address by DHCP.</summary>
        public string Host { get; }

        /// <summary>The TCP port the device listens on.</summary>
        public int Port { get; }

        public CpFlightTcpDefaults(string host, int port)
        {
            Host = host ?? string.Empty;
            Port = port;
        }
    }

    /// <summary>One model of a family: the connection defaults that its device file does not carry.</summary>
    public sealed class CpFlightFamilyModel
    {
        /// <summary>The baud rate of the serial (USB) connection.</summary>
        public const int DefaultBaudRate = CpFlightMcp737Protocol.BaudRate;

        /// <summary>The model name, equal to the Model of its device file.</summary>
        public string Model { get; }

        /// <summary>The baud rate of the serial connection.</summary>
        public int BaudRate { get; }

        /// <summary>What to suggest for a new TCP/IP connection; null when the catalogue gives no defaults.</summary>
        public CpFlightTcpDefaults TcpDefaults { get; }

        public string Description { get; }

        /// <summary>
        /// The file name of the device file of this model (for example <c>device.mcp737el.json</c>), as the configuration
        /// file links it. Empty when the entry names none.
        /// </summary>
        public string Device { get; }

        public CpFlightFamilyModel(string model, int? baudRate = null, CpFlightTcpDefaults tcpDefaults = null, string description = "", string device = "")
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            BaudRate = baudRate ?? DefaultBaudRate;
            TcpDefaults = tcpDefaults;
            Description = description ?? string.Empty;
            Device = device ?? string.Empty;
        }
    }

    /// <summary>A group of models that speak the same protocol, such as the MCP737 panels.</summary>
    public sealed class CpFlightFamilyInfo
    {
        /// <summary>The wire protocol key of the MCP737 text protocol.</summary>
        public const string McpAsciiProtocol = "mcp-ascii";

        /// <summary>The wire protocol key of the Ethernet CDU: framed messages for the screen and the lamps, no Q001.</summary>
        public const string CduAsciiProtocol = "cdu-ascii";

        /// <summary>Short unique name, for example MCP.</summary>
        public string Id { get; }

        /// <summary>Name shown in the picker.</summary>
        public string Label { get; }

        /// <summary>The wire protocol key shared by the models of the family.</summary>
        public string Protocol { get; }

        public IReadOnlyList<CpFlightFamilyModel> Models { get; }

        public CpFlightFamilyInfo(string id, string label, string protocol, IEnumerable<CpFlightFamilyModel> models)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Label = label ?? id;
            Protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
            Models = (models ?? throw new ArgumentNullException(nameof(models))).ToList();
        }
    }
}
