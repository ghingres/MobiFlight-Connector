using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>One value the guided output test shows in one display window.</summary>
    public sealed class CpFlightDisplayTestStep
    {
        /// <summary>The id of the display in the device file, for example "LCD HEADING".</summary>
        public string DisplayId { get; }

        /// <summary>The label of the window, for the owner to read.</summary>
        public string Label { get; }

        /// <summary>The value text that is shown, in the same form a config would give it, for example "188".</summary>
        public string Value { get; }

        /// <summary>The ids of the outputs the test sets first so the window can show the value (the BeforeTest list of the device file).</summary>
        public IReadOnlyList<string> Prerequisites { get; }

        public CpFlightDisplayTestStep(string displayId, string label, string value, IEnumerable<string> prerequisites = null)
        {
            DisplayId = displayId;
            Label = label;
            Value = value;
            Prerequisites = (prerequisites ?? []).ToList();
        }
    }

    /// <summary>
    /// The values the guided output test writes to the seven-segment windows, and the outputs the capture card may
    /// switch. Everything comes from the device file (<c>TestValues</c>, <c>StartValue</c>, <c>BeforeTest</c> and
    /// <c>AfterTest</c> of a display), so a new model needs no code. A value goes through
    /// <see cref="CpFlightMcp737DisplayFormatter"/>, so the panel only ever gets what a config could also send.
    /// </summary>
    public static class CpFlightDisplayTest
    {
        /// <summary>
        /// The steps of the display test, window by window in the order of the device file and value by value in the
        /// order of its <c>TestValues</c>. A window without test values, or a value the formatter has no rule for, is not
        /// offered. Never throws; null gives an empty list.
        /// </summary>
        /// <param name="device">The model's device description, or null when the model has none.</param>
        public static IReadOnlyList<CpFlightDisplayTestStep> Build(CpFlightDeviceDescription device)
        {
            if (device is null) return [];

            return device.Displays
                .SelectMany(display => display.TestValues
                    .Where(value => CpFlightMcp737DisplayFormatter.TryFormat(display, value, out _))
                    .Select(value => new CpFlightDisplayTestStep(
                        display.DisplayId, display.Label, value, display.BeforeTest.Select(requirement => requirement.OutputId))))
                .ToList();
        }

        /// <summary>
        /// Finds the command for one test step. False when the display is unknown or the value is not one of the
        /// test values of that window in the device file, so a request cannot make the panel show anything else.
        /// </summary>
        /// <param name="device">The model's device description.</param>
        /// <param name="displayId">The id of the display in the device file.</param>
        /// <param name="value">The test value of the step.</param>
        /// <param name="displayCommand">The command of the window without a value (for example "V03"), when found.</param>
        /// <param name="command">The V command to send, when found.</param>
        public static bool TryGetCommand(CpFlightDeviceDescription device, string displayId, string value,
            out string displayCommand, out string command)
        {
            displayCommand = null;
            command = null;

            var display = device?.FindDisplayById(displayId);
            if (display is null || value is null) return false;
            if (!display.TestValues.Contains(value)) return false;
            if (!CpFlightMcp737DisplayFormatter.TryFormat(display, value, out command)) return false;

            displayCommand = display.Command;
            return true;
        }

        /// <summary>
        /// Finds the command that writes the <c>StartValue</c> of a window. False when the display is unknown, has no
        /// start value, or the formatter cannot make a command of it.
        /// </summary>
        /// <param name="device">The model's device description.</param>
        /// <param name="displayId">The id of the display in the device file.</param>
        /// <param name="displayCommand">The command of the window without a value (for example "V03"), when found.</param>
        /// <param name="command">The V command to send, when found.</param>
        public static bool TryGetStartCommand(CpFlightDeviceDescription device, string displayId,
            out string displayCommand, out string command)
        {
            displayCommand = null;
            command = null;

            var display = device?.FindDisplayById(displayId);
            if (display is null || string.IsNullOrEmpty(display.StartValue)) return false;
            if (!CpFlightMcp737DisplayFormatter.TryFormat(display, display.StartValue, out command)) return false;

            displayCommand = display.Command;
            return true;
        }

        /// <summary>
        /// The outputs some window names in its <c>BeforeTest</c> or <c>AfterTest</c> list, each once, in the order of the
        /// device file. The capture card offers them as On and Off switches, so a capture can turn a window on before
        /// its knob is turned. Never throws; null gives an empty list.
        /// </summary>
        /// <param name="device">The model's device description, or null when the model has none.</param>
        public static IReadOnlyList<string> SwitchableOutputs(CpFlightDeviceDescription device)
        {
            if (device is null) return [];

            return device.Displays
                .SelectMany(display => display.BeforeTest.Concat(display.AfterTest).Select(requirement => requirement.OutputId))
                .Distinct()
                .ToList();
        }

        /// <summary>True when the capture card may switch the output with this id (see <see cref="SwitchableOutputs"/>).</summary>
        /// <param name="device">The model's device description, or null when the model has none.</param>
        /// <param name="outputId">The id of the output in the device file.</param>
        public static bool IsSwitchable(CpFlightDeviceDescription device, string outputId)
            => outputId is not null && SwitchableOutputs(device).Contains(outputId);
    }
}
