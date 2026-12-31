using System;
using System.Collections.Generic;
using System.Linq;
using MobiFlightCpFlight.Session;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>An output of the device file with the state a display window's test needs it in (before the test) or leaves it in (after the test).</summary>
    public sealed class CpFlightOutputRequirement
    {
        /// <summary>The id of the output in the same device file, for example "V/S WINDOW".</summary>
        public string OutputId { get; }

        /// <summary>The state to set: 1 for on or shown, 0 for off or blank.</summary>
        public int State { get; }

        public CpFlightOutputRequirement(string outputId, int state)
        {
            OutputId = outputId;
            State = state;
        }
    }

    /// <summary>A numeric window (V01 to V06 on the MCP737EL) as MobiFlight sees it: an LcdDisplay output and an analog input.</summary>
    public sealed class CpFlightDisplayInfo
    {
        /// <summary>The start of the command that writes the window, before the value, for example "V03". An encoder with the same command is its knob.</summary>
        public string Command { get; }

        /// <summary>Unique id, also the LcdDisplay address of the output in the joystick definition.</summary>
        public string DisplayId { get; }

        public string Label { get; }

        /// <summary>Optional longer explanation, shown in the generated documentation.</summary>
        public string Description { get; }

        /// <summary>
        /// Outputs set before the window is tested or its knob is captured, in this order, for example the V/S window
        /// output and the V/S LED, because the V/S window stays blank until one of them is on. Empty when the window
        /// shows values on its own.
        /// </summary>
        public IReadOnlyList<CpFlightOutputRequirement> BeforeTest { get; }

        /// <summary>
        /// Outputs set when the window's test or knob step is over, in this order, for example the V/S LED and the V/S
        /// window output off so the window is blank again. Empty when the window is left as the test left it.
        /// </summary>
        public IReadOnlyList<CpFlightOutputRequirement> AfterTest { get; }

        /// <summary>
        /// The values the guided output test shows in the window, in this order. Each one must be a value the window can
        /// show (see <see cref="CpFlightMcp737DisplayFormatter"/>). Empty when the window is not part of the output test.
        /// </summary>
        public IReadOnlyList<string> TestValues { get; }

        /// <summary>
        /// The value written to the window when its knob step of the capture checklist starts, so the window shows
        /// something to turn. Empty when nothing is written.
        /// </summary>
        public string StartValue { get; }

        /// <summary>How many characters the window shows, which follows from its format; 0 without a format.</summary>
        public int Columns => Format?.Columns ?? 0;

        /// <summary>How a value is written to the window, or null when nothing can be written to it. A device file always gives one.</summary>
        public CpFlightDisplayFormat Format { get; }

        public CpFlightDisplayInfo(string command, string displayId, string label, string description = "",
            IEnumerable<CpFlightOutputRequirement> beforeTest = null, IEnumerable<CpFlightOutputRequirement> afterTest = null,
            IEnumerable<string> testValues = null, string startValue = null, CpFlightDisplayFormat format = null)
        {
            Command = command;
            DisplayId = displayId;
            Label = label;
            Description = description ?? string.Empty;
            BeforeTest = (beforeTest ?? []).ToList();
            AfterTest = (afterTest ?? []).ToList();
            TestValues = (testValues ?? []).ToList();
            StartValue = startValue ?? string.Empty;
            Format = format;
        }
    }

    /// <summary>
    /// Everything the host needs to know about one CPFlight model: its keys, LED outputs and displays.
    /// Instances are read from a <c>device.&lt;name&gt;.json</c> file by <see cref="CpFlightDeviceDescriptionLoader"/>,
    /// so a new panel is added by writing a file, not by changing code.
    /// </summary>
    public sealed class CpFlightDeviceDescription
    {
        private readonly Dictionary<string, CpFlightKeyInfo> keysByCommand;
        private readonly Dictionary<string, CpFlightSwitchGroup> switchGroupsByCommand;
        private readonly Dictionary<string, CpFlightDisplayInfo> displaysByCommand;
        private readonly Dictionary<string, CpFlightDisplayInfo> displaysById;
        private readonly Dictionary<string, CpFlightOutputInfo> outputsById;
        private readonly Dictionary<string, CpFlightValueInfo> valuesById;
        private readonly Dictionary<int, CpFlightEncoderInfo> encodersByAxisId;

        /// <summary>The model name the panel reports, for example "MCP737EL".</summary>
        public string Model { get; }

        /// <summary>Human-readable device name.</summary>
        public string Label { get; }

        /// <summary>
        /// How this model can be connected: <see cref="CpFlightEndpointType.Serial"/> for the USB (or RS232) COM port,
        /// <see cref="CpFlightEndpointType.Tcp"/> for Ethernet. The device file lists them in "Connections"; a file
        /// without that entry means USB only, which is what every model before the Ethernet PRO does.
        /// </summary>
        public IReadOnlyList<CpFlightEndpointType> Connections { get; }

        public IReadOnlyList<CpFlightKeyInfo> Keys { get; }

        public IReadOnlyList<CpFlightOutputInfo> Outputs { get; }

        public IReadOnlyList<CpFlightDisplayInfo> Displays { get; }

        /// <summary>The knobs and selectors that report a number, with or without a window.</summary>
        public IReadOnlyList<CpFlightEncoderInfo> Encoders { get; }

        /// <summary>The head of the MobiFlight joystick definition of this model, or null when it is not offered as a joystick.</summary>
        public CpFlightJoystickInfo Joystick { get; }

        /// <summary>How long the program waits around the commands it sends; the defaults when the file does not say. Never null.</summary>
        public CpFlightTimingInfo Timing { get; }

        /// <summary>
        /// The finished values the module sends in one go, and may accept as well (a radio frequency, for example).
        /// Empty for a model whose file has no "Values" section, such as the MCP737 files.
        /// </summary>
        public IReadOnlyList<CpFlightValueInfo> Values { get; }

        /// <summary>The two-position switches, in the order of their "on" keys in the file.</summary>
        public IReadOnlyList<CpFlightSwitchGroup> SwitchGroups { get; }

        /// <summary>The output that switches the power of the panel (the battery), or null when the file marks none with PanelPower.</summary>
        public CpFlightOutputInfo PanelPowerOutput { get; }

        /// <summary>The screen, lamps and side of an Ethernet CDU; null for every other device.</summary>
        public CpFlightCduInfo Cdu { get; }

        /// <summary>The side this description is for, for example "CAPT"; empty for a model without sides.</summary>
        public string SideId => Cdu?.Side.Id ?? string.Empty;

        /// <summary>Where the description was read from (a file path), for error messages and logs.</summary>
        public string SourceName { get; }

        /// <summary>
        /// Builds a description from already-validated parts. Use <see cref="CpFlightDeviceDescriptionValidator"/>
        /// to check parts that came from a file; this constructor only indexes them. Duplicate ids make the
        /// constructor throw, so a bad description can never be half-built.
        /// </summary>
        /// <param name="connections">How the model can be connected; null or empty means USB (serial) only.</param>
        /// <param name="values">The named values of the model; null means none.</param>
        /// <param name="encoders">The knobs and selectors that report a number; null means none.</param>
        /// <param name="joystick">The head of the joystick definition; null means the model is not offered as a joystick.</param>
        /// <param name="timing">The waiting times; null means the defaults.</param>
        /// <param name="cdu">The screen, lamps and side of an Ethernet CDU; null for every other device.</param>
        public CpFlightDeviceDescription(string model, string label, IEnumerable<CpFlightKeyInfo> keys,
            IEnumerable<CpFlightOutputInfo> outputs, IEnumerable<CpFlightDisplayInfo> displays, string sourceName = "",
            IEnumerable<CpFlightEndpointType> connections = null, IEnumerable<CpFlightValueInfo> values = null,
            IEnumerable<CpFlightEncoderInfo> encoders = null, CpFlightJoystickInfo joystick = null,
            CpFlightTimingInfo timing = null, CpFlightCduInfo cdu = null)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            Label = label ?? model;
            SourceName = sourceName ?? string.Empty;
            var connectionList = (connections ?? Enumerable.Empty<CpFlightEndpointType>()).Distinct().ToList();
            Connections = connectionList.Count > 0 ? connectionList : new List<CpFlightEndpointType> { CpFlightEndpointType.Serial };
            Keys = keys.ToList();
            Outputs = outputs.ToList();
            Displays = displays.ToList();
            Encoders = (encoders ?? []).ToList();
            Joystick = joystick;
            Timing = timing ?? new CpFlightTimingInfo();
            Cdu = cdu;
            Values = (values ?? Enumerable.Empty<CpFlightValueInfo>()).ToList();

            keysByCommand = Keys.Select(key => (key.Command, Key: key))
                .Concat(Keys.Where(key => key.ReleaseCommand is not null).Select(key => (Command: key.ReleaseCommand, Key: key)))
                .ToDictionary(entry => entry.Command, entry => entry.Key);
            displaysByCommand = Displays.ToDictionary(display => display.Command);
            displaysById = Displays.ToDictionary(display => display.DisplayId);
            outputsById = Outputs.ToDictionary(output => output.Id);
            valuesById = Values.ToDictionary(value => value.Id);
            encodersByAxisId = Encoders.ToDictionary(encoder => encoder.AxisId);
            PanelPowerOutput = Outputs.FirstOrDefault(output => output.PanelPower);

            // The validator guarantees that every group has one "on" and one "off" key, and that the "on" key has a button.
            var offCommands = Keys.Where(key => key.Kind == CpFlightKeyKind.SwitchOff).ToDictionary(key => key.GroupLabel, key => key.Command);
            SwitchGroups = Keys.Where(key => key.Kind == CpFlightKeyKind.SwitchOn)
                .Select(key => new CpFlightSwitchGroup(key.GroupLabel, key.Button.Value, key.Command, offCommands[key.GroupLabel]))
                .ToList();
            switchGroupsByCommand = SwitchGroups
                .SelectMany(group => new[] { (Command: group.OnCommand, Group: group), (Command: group.OffCommand, Group: group) })
                .ToDictionary(entry => entry.Command, entry => entry.Group);
        }

        /// <summary>True when the model can be connected the given way.</summary>
        public bool SupportsConnection(CpFlightEndpointType connection) => Connections.Contains(connection);

        /// <summary>The key the panel reports with this command (for example "K021"), pressed or let go, or null when the file has none.</summary>
        public CpFlightKeyInfo FindKey(string command)
            => command is not null && keysByCommand.TryGetValue(command, out var key) ? key : null;

        /// <summary>The window that is written with this command (for example "V03"), or null when the file has none.</summary>
        public CpFlightDisplayInfo FindDisplay(string command)
            => command is not null && displaysByCommand.TryGetValue(command, out var display) ? display : null;

        public CpFlightDisplayInfo FindDisplayById(string displayId)
            => displayId is not null && displaysById.TryGetValue(displayId, out var display) ? display : null;

        public CpFlightOutputInfo FindOutput(string outputId)
            => outputId is not null && outputsById.TryGetValue(outputId, out var output) ? output : null;

        /// <summary>The named value with this id, or null when the file declares none.</summary>
        public CpFlightValueInfo FindValue(string valueId)
            => valueId is not null && valuesById.TryGetValue(valueId, out var value) ? value : null;

        /// <summary>The value the panel sends at this offset with this size, or null when the file declares none.</summary>
        public CpFlightValueInfo FindValueAt(int offset, int size)
            => Values.FirstOrDefault(value => value.Parts.Any(part => part.IsOffset && part.Offset == offset && part.Size == size));

        /// <summary>The value that has this axis id in the joystick definition, or null when the file gives the id to none.</summary>
        public CpFlightValueInfo FindValueByAxisId(int axisId)
            => Values.FirstOrDefault(value => value.AxisId == axisId);

        /// <summary>The knob or selector that has this axis id in the joystick definition (for example 48), or null when the file gives the id to none.</summary>
        public CpFlightEncoderInfo FindEncoderByAxisId(int axisId)
            => encodersByAxisId.TryGetValue(axisId, out var encoder) ? encoder : null;

        /// <summary>True when the panel or module reports numbers with this command (for example "V03"): it has a knob or a window for it.</summary>
        public bool ReportsValue(string command)
            => FindDisplay(command) is not null || FindEncoder(command) is not null || FindTextValue(command) is not null;

        /// <summary>The <see cref="CpFlightValueKind.PlainNumber"/> value with this command, for example "HF1A", or null when the file has none.</summary>
        public CpFlightValueInfo FindTextValue(string command)
            => Values.FirstOrDefault(value => value.Kind == CpFlightValueKind.PlainNumber && value.Command == command);

        /// <summary>The encoder with this command, for example "V10", or null when the device has none.</summary>
        public CpFlightEncoderInfo FindEncoder(string command)
            => Encoders.FirstOrDefault(encoder => encoder.Command == command);

        /// <summary>
        /// The <see cref="CpFlightEncoderKind.Position"/> knob that sent this message: its command followed by digits only, for
        /// example "WXR_AN010530". Null for any other text.
        /// </summary>
        public CpFlightEncoderInfo FindPositionKnob(string message)
            => Encoders.FirstOrDefault(encoder => encoder.Kind == CpFlightEncoderKind.Position && IsCommandWithNumber(message, encoder.Command));

        /// <summary>
        /// The <see cref="CpFlightValueKind.PlainNumber"/> value this message carries: its command followed by digits only, for
        /// example "HF1A1234". Null for any other text.
        /// </summary>
        public CpFlightValueInfo FindTextValueIn(string message)
            => Values.FirstOrDefault(value => value.Kind == CpFlightValueKind.PlainNumber && IsCommandWithNumber(message, value.Command));

        private static bool IsCommandWithNumber(string message, string command)
            => message.Length > command.Length
                && message.StartsWith(command, StringComparison.Ordinal)
                && message.Skip(command.Length).All(char.IsAsciiDigit);

        /// <summary>The switch one of whose two positions the panel reports with this command, or null for a momentary or unknown key.</summary>
        public CpFlightSwitchGroup FindSwitchGroup(string command)
            => command is not null && switchGroupsByCommand.TryGetValue(command, out var group) ? group : null;
    }
}
