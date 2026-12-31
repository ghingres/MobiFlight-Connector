using MobiFlightCpFlight.Session;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System.Collections.Generic;

namespace MobiFlight.BrowserMessages.Outgoing
{
    /// <summary>One serial port the user can pick for a CPFlight panel.</summary>
    internal class CpFlightPortOption
    {
        /// <summary>The port name, for example "COM5".</summary>
        public string PortName { get; set; }

        /// <summary>True when the port looks like a CPFlight panel (FTDI USB serial chip); such ports are listed first.</summary>
        public bool IsCandidate { get; set; }
    }

    /// <summary>One panel model the user can add, with the ways it can be connected.</summary>
    internal class CpFlightModelOption
    {
        /// <summary>The model name the panel reports, for example "MCP737PRO". Stored in the endpoint.</summary>
        public string Model { get; set; }

        /// <summary>Human-readable name, for example "CPFlight MCP737PRO mode control panel (PRO, PRO2, PRO3)".</summary>
        public string Label { get; set; }

        /// <summary>How the model can be connected: Serial (USB) and/or Tcp (Ethernet).</summary>
        [JsonProperty(ItemConverterType = typeof(StringEnumConverter))]
        public List<CpFlightEndpointType> Connections { get; set; } = [];

        /// <summary>The id of the family the model belongs to in the family catalogue, for example "MCP". Empty when the catalogue does not list the model.</summary>
        public string Family { get; set; } = string.Empty;

        /// <summary>The family's name for the picker, for example "Mode control panel (MCP)". Empty when the model has no family.</summary>
        public string FamilyLabel { get; set; } = string.Empty;

        /// <summary>The address a new TCP/IP panel of this model starts with. Empty when the catalogue gives none (the device uses DHCP, or the model has no TCP/IP).</summary>
        public string DefaultHost { get; set; } = string.Empty;

        /// <summary>The TCP port a new TCP/IP panel of this model starts with; the general default when the catalogue gives none.</summary>
        public int DefaultTcpPort { get; set; }

        /// <summary>The sides the model can be used on, the default one first. Empty for a model without sides.</summary>
        public List<CpFlightSideOption> Sides { get; set; } = [];
    }

    /// <summary>A side a CDU can be used on, as the dialog offers it.</summary>
    /// <param name="Id">The value stored in the endpoint, for example "FO".</param>
    /// <param name="Label">The name shown in the dialog.</param>
    internal sealed record CpFlightSideOption(string Id, string Label);

    /// <summary>
    /// Tells the frontend everything the CPFlight dialog needs: what is configured, what can be configured and
    /// what is wrong with the last change the user tried to apply.
    /// </summary>
    internal class CpFlightSettingsUpdate
    {
        /// <summary>The configured endpoints, as stored.</summary>
        public List<CpFlightEndpoint> Endpoints { get; set; } = [];

        /// <summary>True when unknown serial ports are probed for CPFlight panels.</summary>
        public bool AutoDetect { get; set; }

        /// <summary>The device models that can be added and how each can be connected, read from the device description files.</summary>
        public List<CpFlightModelOption> Models { get; set; } = [];

        /// <summary>The model the form for a new panel starts with; empty when the configuration file could not be read.</summary>
        public string DefaultModel { get; set; } = string.Empty;

        /// <summary>The TCP port suggested for a new TCP/IP endpoint.</summary>
        public int DefaultTcpPort { get; set; }

        /// <summary>The connect timeout (seconds) suggested for a new TCP/IP endpoint.</summary>
        public int DefaultConnectTimeoutSeconds { get; set; }

        /// <summary>The serial ports of this PC, panel candidates first.</summary>
        public List<CpFlightPortOption> Ports { get; set; } = [];

        /// <summary>Why the last update was refused, one code per fault; the dialog translates them. Empty when it was accepted or none was sent.</summary>
        public List<CpFlightProblem> Problems { get; set; } = [];
    }
}
