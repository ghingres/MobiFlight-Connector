using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace MobiFlightCpFlight.Session
{
    /// <summary>
    /// What is wrong with the CPFlight settings the user tried to apply. The frontend turns each code into a translated
    /// sentence, so the names are part of the message contract: they must match <c>CpFlightProblemCode</c> in
    /// <c>frontend/src/lib/cpflight.ts</c> and the keys under <c>ControllerManagement.CpFlight.Problems</c> in the locale files.
    /// </summary>
    public enum CpFlightProblemCode
    {
        /// <summary>The list contains an entry that is empty (null).</summary>
        EntryEmpty,

        /// <summary>The name is not 1 to 16 letters, digits, '-' or '_'.</summary>
        NameInvalid,

        /// <summary>No device description exists for the model.</summary>
        ModelUnknown,

        /// <summary>The model cannot be connected the way the entry says (for example a USB-only model by TCP/IP).</summary>
        ConnectionNotSupported,

        /// <summary>The model does not have the side the entry says (captain or first officer).</summary>
        SideInvalid,

        /// <summary>Another panel of the same model already uses the name.</summary>
        NameInUse,

        /// <summary>The serial port is not a COM port name such as COM5.</summary>
        PortInvalid,

        /// <summary>A TCP/IP panel has no host name or IP address, or it contains spaces.</summary>
        HostMissing,

        /// <summary>The TCP port is outside 1 to 65535.</summary>
        TcpPortInvalid,

        /// <summary>The connect timeout is outside its allowed range.</summary>
        TimeoutInvalid,

        /// <summary>Another panel already uses the same port or address.</summary>
        ConnectionInUse,

        /// <summary>The message from the frontend had no list of panels at all.</summary>
        ListMissing,

        /// <summary>The settings could not be written to the user settings file; <see cref="CpFlightProblem.Detail"/> says why.</summary>
        SaveFailed,
    }

    /// <summary>One problem with the settings, as sent to the frontend: a code, and the panel it belongs to when there is one.</summary>
    public sealed class CpFlightProblem
    {
        public CpFlightProblem(CpFlightProblemCode code, string name = null, string detail = null)
        {
            Code = code;
            Name = name;
            Detail = detail;
        }

        /// <summary>What is wrong. Sent as the name of the code, for example "NameInvalid".</summary>
        [JsonConverter(typeof(StringEnumConverter))]
        public CpFlightProblemCode Code { get; }

        /// <summary>The name of the panel the problem belongs to; null or empty when it belongs to the whole list.</summary>
        public string Name { get; }

        /// <summary>Technical text for the few problems that carry one (the reason a save failed); null otherwise.</summary>
        public string Detail { get; }

        /// <summary>A short English sentence for the log. The dialog does not show it: it translates <see cref="Code"/>.</summary>
        public string Describe()
        {
            var label = string.IsNullOrWhiteSpace(Name) ? "The list" : $"Panel {Name}";

            return Code switch
            {
                CpFlightProblemCode.EntryEmpty => "The list contains an empty entry.",
                CpFlightProblemCode.NameInvalid => $"{label}: the name must be 1 to 16 letters, digits, '-' or '_'.",
                CpFlightProblemCode.ModelUnknown => $"{label}: the model is not known.",
                CpFlightProblemCode.ConnectionNotSupported => $"{label}: the model cannot be connected this way.",
                CpFlightProblemCode.SideInvalid => $"{label}: the model has no such side.",
                CpFlightProblemCode.NameInUse => $"{label}: another panel of this model already uses this name.",
                CpFlightProblemCode.PortInvalid => $"{label}: the serial port must look like COM5.",
                CpFlightProblemCode.HostMissing => $"{label}: enter the host name or IP address.",
                CpFlightProblemCode.TcpPortInvalid => $"{label}: the TCP port must be between 1 and {CpFlightEndpointList.MaxTcpPort}.",
                CpFlightProblemCode.TimeoutInvalid =>
                    $"{label}: the connect timeout must be between {CpFlightEndpoint.MinConnectTimeoutSeconds} and {CpFlightEndpoint.MaxConnectTimeoutSeconds} seconds.",
                CpFlightProblemCode.ConnectionInUse => $"{label}: another panel already uses this port or address.",
                CpFlightProblemCode.ListMissing => "The message has no list of panels.",
                CpFlightProblemCode.SaveFailed => $"The settings could not be saved: {Detail}",
                _ => $"{label}: {Code}.",
            };
        }
    }
}
