using System;
using System.Collections.Generic;
using System.Linq;
using MobiFlightCpFlight.Session;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>How a key behaves, which decides how its K message is turned into a button event.</summary>
    public enum CpFlightKeyKind
    {
        /// <summary>One message per press-and-release; the panel reports it on release.</summary>
        Momentary,
        /// <summary>The "on" position of a two-position switch.</summary>
        SwitchOn,
        /// <summary>The "off" position of a two-position switch. Its id is always the "on" key id plus one.</summary>
        SwitchOff
    }

    /// <summary>One key (button or switch position) the panel reports as <c>K&lt;id&gt;</c>.</summary>
    public sealed class CpFlightKeyInfo
    {
        /// <summary>The number after K in the panel message.</summary>
        public int KeyId { get; }

        /// <summary>The name shown to the user.</summary>
        public string Label { get; }

        public CpFlightKeyKind Kind { get; }

        /// <summary>Optional longer explanation, shown in the generated documentation.</summary>
        public string Description { get; }

        /// <summary>
        /// The label of the button in the joystick definition. The normal label, unless the device file gives another one:
        /// a switch is one button there, so its "on" key carries the name of the whole switch.
        /// </summary>
        public string JoystickLabel { get; }

        public CpFlightKeyInfo(int keyId, string label, CpFlightKeyKind kind, string description = "", string joystickLabel = null)
        {
            KeyId = keyId;
            Label = label;
            JoystickLabel = joystickLabel ?? label;
            Kind = kind;
            Description = description ?? string.Empty;
        }
    }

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
        /// <summary>The number after V in the panel message (1 for V01).</summary>
        public int DisplayIndex { get; }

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

        /// <summary>The axis id of the window's knob in the joystick definition, or null for a window without a knob.</summary>
        public int? AxisId { get; }

        /// <summary>How many characters the window shows, or 0 when the device file does not say.</summary>
        public int Columns { get; }

        /// <summary>How a value is written to the window, or null when nothing can be written to it. A device file always gives one.</summary>
        public CpFlightDisplayFormat Format { get; }

        public CpFlightDisplayInfo(int displayIndex, string displayId, string label, string description = "",
            IEnumerable<CpFlightOutputRequirement> beforeTest = null, IEnumerable<CpFlightOutputRequirement> afterTest = null,
            IEnumerable<string> testValues = null, string startValue = null, int? axisId = null, int columns = 0,
            CpFlightDisplayFormat format = null)
        {
            DisplayIndex = displayIndex;
            DisplayId = displayId;
            Label = label;
            Description = description ?? string.Empty;
            BeforeTest = (beforeTest ?? []).ToList();
            AfterTest = (afterTest ?? []).ToList();
            TestValues = (testValues ?? []).ToList();
            StartValue = startValue ?? string.Empty;
            AxisId = axisId;
            Columns = columns;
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
        private readonly Dictionary<int, CpFlightKeyInfo> keysById;
        private readonly Dictionary<int, CpFlightDisplayInfo> displaysByIndex;
        private readonly Dictionary<string, CpFlightDisplayInfo> displaysById;
        private readonly Dictionary<string, CpFlightOutputInfo> outputsById;
        private readonly Dictionary<string, CpFlightValueInfo> valuesById;
        // The number after V in the panel message, by the axis id of the joystick definition.
        private readonly Dictionary<int, int> displayIndexesByAxisId;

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

        /// <summary>The values the panel reports that have no window the host can write, such as the bank angle selector.</summary>
        public IReadOnlyList<CpFlightInputAxisInfo> InputAxes { get; }

        /// <summary>The head of the MobiFlight joystick definition of this model, or null when it is not offered as a joystick.</summary>
        public CpFlightJoystickInfo Joystick { get; }

        /// <summary>How long the program waits around the commands it sends; the defaults when the file does not say. Never null.</summary>
        public CpFlightTimingInfo Timing { get; }

        /// <summary>
        /// The named values the module exchanges with the host at FSUIPC style offsets (frequencies, for example).
        /// Empty for a model whose file has no "Values" section, such as the MCP737 files.
        /// </summary>
        public IReadOnlyList<CpFlightValueInfo> Values { get; }

        /// <summary>The "on" key id of each two-position switch; the "off" key is the next id.</summary>
        public IReadOnlyList<int> SwitchGroups { get; }

        /// <summary>Where the description was read from (a file path), for error messages and logs.</summary>
        public string SourceName { get; }

        /// <summary>
        /// Builds a description from already-validated parts. Use <see cref="CpFlightDeviceDescriptionValidator"/>
        /// to check parts that came from a file; this constructor only indexes them. Duplicate ids make the
        /// constructor throw, so a bad description can never be half-built.
        /// </summary>
        /// <param name="connections">How the model can be connected; null or empty means USB (serial) only.</param>
        /// <param name="values">The named values of the model; null means none.</param>
        /// <param name="inputAxes">The reported values without a window; null means none.</param>
        /// <param name="joystick">The head of the joystick definition; null means the model is not offered as a joystick.</param>
        /// <param name="timing">The waiting times; null means the defaults.</param>
        public CpFlightDeviceDescription(string model, string label, IEnumerable<CpFlightKeyInfo> keys,
            IEnumerable<CpFlightOutputInfo> outputs, IEnumerable<CpFlightDisplayInfo> displays, string sourceName = "",
            IEnumerable<CpFlightEndpointType> connections = null, IEnumerable<CpFlightValueInfo> values = null,
            IEnumerable<CpFlightInputAxisInfo> inputAxes = null, CpFlightJoystickInfo joystick = null,
            CpFlightTimingInfo timing = null)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            Label = label ?? model;
            SourceName = sourceName ?? string.Empty;
            var connectionList = (connections ?? Enumerable.Empty<CpFlightEndpointType>()).Distinct().ToList();
            Connections = connectionList.Count > 0 ? connectionList : new List<CpFlightEndpointType> { CpFlightEndpointType.Serial };
            Keys = keys.ToList();
            Outputs = outputs.ToList();
            Displays = displays.ToList();
            InputAxes = (inputAxes ?? []).ToList();
            Joystick = joystick;
            Timing = timing ?? new CpFlightTimingInfo();
            Values = (values ?? Enumerable.Empty<CpFlightValueInfo>()).ToList();

            keysById = Keys.ToDictionary(key => key.KeyId);
            displaysByIndex = Displays.ToDictionary(display => display.DisplayIndex);
            displaysById = Displays.ToDictionary(display => display.DisplayId);
            outputsById = Outputs.ToDictionary(output => output.Id);
            valuesById = Values.ToDictionary(value => value.Id);
            displayIndexesByAxisId = Displays.Where(display => display.AxisId is not null)
                .Select(display => (AxisId: display.AxisId.Value, display.DisplayIndex))
                .Concat(InputAxes.Select(axis => (axis.AxisId, axis.DisplayIndex)))
                .ToDictionary(entry => entry.AxisId, entry => entry.DisplayIndex);

            SwitchGroups = Keys.Where(key => key.Kind == CpFlightKeyKind.SwitchOn).Select(key => key.KeyId).ToList();
        }

        /// <summary>True when the model can be connected the given way.</summary>
        public bool SupportsConnection(CpFlightEndpointType connection) => Connections.Contains(connection);

        public CpFlightKeyInfo FindKey(int keyId)
            => keysById.TryGetValue(keyId, out var key) ? key : null;

        public CpFlightDisplayInfo FindDisplay(int displayIndex)
            => displaysByIndex.TryGetValue(displayIndex, out var display) ? display : null;

        public CpFlightDisplayInfo FindDisplayById(string displayId)
            => displayId is not null && displaysById.TryGetValue(displayId, out var display) ? display : null;

        public CpFlightOutputInfo FindOutput(string outputId)
            => outputId is not null && outputsById.TryGetValue(outputId, out var output) ? output : null;

        /// <summary>The named value with this id, or null when the file declares none.</summary>
        public CpFlightValueInfo FindValue(string valueId)
            => valueId is not null && valuesById.TryGetValue(valueId, out var value) ? value : null;

        /// <summary>
        /// The number after V the panel reports for an axis of the joystick definition: the index of the display or of the
        /// input axis that has this <c>AxisId</c> in the device file. Null when the file gives the axis id to neither.
        /// </summary>
        /// <param name="axisId">The axis id in the joystick definition, for example 48.</param>
        public int? FindDisplayIndexByAxisId(int axisId)
            => displayIndexesByAxisId.TryGetValue(axisId, out var displayIndex) ? displayIndex : null;

        /// <summary>The "on" key id of the switch this key belongs to, or -1 for a momentary or unknown key.</summary>
        public int GetSwitchGroup(int keyId)
        {
            var key = FindKey(keyId);
            if (key is null) return -1;
            if (key.Kind == CpFlightKeyKind.SwitchOn) return keyId;
            // The validator guarantees that the "off" key of a switch follows its "on" key.
            if (key.Kind == CpFlightKeyKind.SwitchOff) return keyId - 1;
            return -1;
        }

        public bool IsSwitchOn(int keyId) => FindKey(keyId)?.Kind == CpFlightKeyKind.SwitchOn;
    }
}
