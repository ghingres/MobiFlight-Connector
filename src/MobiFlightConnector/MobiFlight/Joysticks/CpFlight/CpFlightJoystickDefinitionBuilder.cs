using MobiFlightCpFlight.Protocol;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// Builds the MobiFlight joystick definition of a CPFlight panel from its device file, so the buttons, axes and
    /// outputs are described in one place. Pure: it reads no file and writes none.
    /// </summary>
    internal static class CpFlightJoystickDefinitionBuilder
    {
        /// <summary>The output type MobiFlight uses for a text window. A LED has no type, as in MobiFlight's own files.</summary>
        private const string DisplayOutputType = "LcdDisplay";

        /// <summary>
        /// The definition the device file describes, or null when the file has no Joystick block. The inputs are the
        /// momentary keys, the switches (one button each, with the id of the "on" key), the knobs of the windows and the
        /// input axes; the outputs are the LEDs and functions, then the windows. Each group keeps the order of the file.
        /// </summary>
        public static JoystickDefinition Build(CpFlightDeviceDescription device)
        {
            ArgumentNullException.ThrowIfNull(device);
            if (device.Joystick is null) return null;

            return new JoystickDefinition
            {
                InstanceName = device.Joystick.InstanceName,
                VendorId = device.Joystick.VendorId,
                ProductId = device.Joystick.ProductId,
                Inputs = BuildInputs(device),
                Outputs = BuildOutputs(device)
            };
        }

        private static List<JoystickInput> BuildInputs(CpFlightDeviceDescription device)
            =>
            [
                .. ButtonsOfKind(device, CpFlightKeyKind.Momentary),
                .. ButtonsOfKind(device, CpFlightKeyKind.SwitchOn),
                .. device.Displays.Where(display => display.AxisId is not null).Select(display => Axis(display.AxisId.Value, display.Label)),
                .. device.InputAxes.Select(axis => Axis(axis.AxisId, axis.Label))
            ];

        // The "off" key of a switch has no button of its own: it is the release of the "on" key's button.
        private static IEnumerable<JoystickInput> ButtonsOfKind(CpFlightDeviceDescription device, CpFlightKeyKind kind)
            => device.Keys.Where(key => key.Kind == kind)
                .Select(key => new JoystickInput { Id = key.KeyId, Type = JoystickDeviceType.Button, Label = key.JoystickLabel });

        private static JoystickInput Axis(int axisId, string label)
            => new() { Id = axisId, Type = JoystickDeviceType.Axis, Label = label };

        // The schema limits every number below to what fits in a byte; checked makes a mistake there fail loudly.
        private static List<JoystickOutput> BuildOutputs(CpFlightDeviceDescription device)
            =>
            [
                .. device.Outputs.Select(output => new JoystickOutput
                {
                    Id = output.Id,
                    Label = output.JoystickLabel,
                    Byte = checked((byte)output.JoystickByte)
                }),
                .. device.Displays.Select(display => new JoystickOutput
                {
                    Id = display.DisplayId,
                    Type = DisplayOutputType,
                    Label = display.Label,
                    Byte = checked((byte)display.DisplayIndex),
                    Cols = checked((byte)display.Columns),
                    Lines = 1
                })
            ];
    }
}
