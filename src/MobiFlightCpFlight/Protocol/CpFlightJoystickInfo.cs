using System;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>Which joystick definition goes first when a file on disk and the device file describe the same controller.</summary>
    public enum CpFlightJoystickMode
    {
        /// <summary>A <c>*.joystick.json</c> file on disk goes first; the generated definition is used when there is none.</summary>
        Use,
        /// <summary>The generated definition goes first, whatever is on disk.</summary>
        Override
    }

    /// <summary>
    /// The <c>Joystick</c> block of a device file: the head of the MobiFlight joystick definition that is generated from
    /// that file. The buttons, axes and outputs of the definition come from the rest of the file.
    /// </summary>
    public sealed class CpFlightJoystickInfo
    {
        /// <summary>Every joystick definition of a CPFlight panel starts with this; the model name follows.</summary>
        public const string InstanceNamePrefix = "CPFlight ";

        /// <summary>The controller name in MobiFlight, for example "CPFlight MCP737EL".</summary>
        public string InstanceName { get; }

        /// <summary>The USB vendor id. MobiFlight requires one for a definition with outputs; a CPFlight panel is never matched by it.</summary>
        public int VendorId { get; }

        /// <summary>The USB product id; see <see cref="VendorId"/>.</summary>
        public int ProductId { get; }

        public CpFlightJoystickMode Mode { get; }

        public CpFlightJoystickInfo(string instanceName, int vendorId, int productId, CpFlightJoystickMode mode = CpFlightJoystickMode.Use)
        {
            InstanceName = instanceName ?? throw new ArgumentNullException(nameof(instanceName));
            VendorId = vendorId;
            ProductId = productId;
            Mode = mode;
        }

        /// <summary>The instance name a model must have, for example "CPFlight MCP737NG" for "MCP737NG".</summary>
        public static string InstanceNameFor(string model) => InstanceNamePrefix + model;
    }

    /// <summary>A value the panel reports with a <c>V</c> message that has no window the host can write, such as the bank angle selector (V09).</summary>
    public sealed class CpFlightInputAxisInfo
    {
        /// <summary>The number after V in the panel message (9 for V09).</summary>
        public int DisplayIndex { get; }

        /// <summary>The name shown to the user.</summary>
        public string Label { get; }

        /// <summary>The axis id in the joystick definition.</summary>
        public int AxisId { get; }

        /// <summary>Optional longer explanation.</summary>
        public string Description { get; }

        public CpFlightInputAxisInfo(int displayIndex, string label, int axisId, string description = "")
        {
            DisplayIndex = displayIndex;
            Label = label;
            AxisId = axisId;
            Description = description ?? string.Empty;
        }
    }
}
