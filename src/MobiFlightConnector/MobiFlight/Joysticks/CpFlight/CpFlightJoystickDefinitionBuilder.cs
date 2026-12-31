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
        /// momentary keys, the switches (one button each, the one of the "on" key), the selector positions, the direction buttons of the relative encoders and the encoders; the outputs are the
        /// LEDs and functions, then the windows, then the values a config can write. Each group keeps the order of the file.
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
                .. ButtonsOfKind(device, CpFlightKeyKind.Position),
                .. device.Encoders.Where(encoder => encoder.Kind == CpFlightEncoderKind.Relative).SelectMany(DirectionButtons),
                .. device.Encoders.Where(encoder => encoder.OnButton is not null)
                    .Select(encoder => new JoystickInput { Id = encoder.OnButton.Value, Type = JoystickDeviceType.Button, Label = encoder.OnLabel }),
                .. device.Encoders.Select(encoder => new JoystickInput { Id = encoder.AxisId, Type = JoystickDeviceType.Axis, Label = encoder.Label }),
                .. device.Values.Select(value => new JoystickInput { Id = value.AxisId, Type = JoystickDeviceType.Axis, Label = value.Label })
            ];

        // A relative encoder is an axis that gives the step, and one button for each direction.
        private static IEnumerable<JoystickInput> DirectionButtons(CpFlightEncoderInfo encoder)
            =>
            [
                new JoystickInput { Id = encoder.DecreaseButton.Value, Type = JoystickDeviceType.Button, Label = encoder.DecreaseLabel },
                new JoystickInput { Id = encoder.IncreaseButton.Value, Type = JoystickDeviceType.Button, Label = encoder.IncreaseLabel }
            ];

        // The "off" key of a switch has no button of its own: it is the release of the "on" key's button.
        private static IEnumerable<JoystickInput> ButtonsOfKind(CpFlightDeviceDescription device, CpFlightKeyKind kind)
            => device.Keys.Where(key => key.Kind == kind)
                .Select(key => new JoystickInput { Id = key.Button.Value, Type = JoystickDeviceType.Button, Label = key.ButtonLabel });

        // A definition gives every output its own byte. A CPFlight panel is never sent bytes, and saved configs refer to an
        // output by its label and to a window by its id, so the numbers only have to differ: the windows get 1 and up, the
        // outputs follow. The validator limits the count to what fits in a byte; checked makes a mistake there fail loudly.
        private static List<JoystickOutput> BuildOutputs(CpFlightDeviceDescription device)
            =>
            [
                .. device.Outputs.Select((output, index) => new JoystickOutput
                {
                    Id = output.Id,
                    Label = output.Label,
                    Byte = checked((byte)(device.Displays.Count + index + 1))
                }),
                .. device.Displays.Select((display, index) => new JoystickOutput
                {
                    Id = display.DisplayId,
                    Type = DisplayOutputType,
                    Label = display.Label,
                    Byte = checked((byte)(index + 1)),
                    Cols = checked((byte)display.Columns),
                    Lines = 1
                }),
                .. device.Values.Where(value => value.Writable).Select((value, index) => new JoystickOutput
                {
                    Id = value.Id,
                    Type = DisplayOutputType,
                    Label = value.Label,
                    Byte = checked((byte)(device.Displays.Count + device.Outputs.Count + index + 1)),
                    Cols = checked((byte)CpFlightValueFormatter.ColumnsOf(value.Kind)),
                    Lines = 1
                }),
                // The lamps of an Ethernet CDU, which has no windows and no writable values.
                .. (device.Cdu?.Lamps.Positions ?? []).Select(lamp => new JoystickOutput
                {
                    Id = lamp.Id,
                    Label = lamp.Id,
                    Byte = checked((byte)(device.Displays.Count + device.Outputs.Count + device.Values.Count + lamp.Position))
                })
            ];
    }
}
