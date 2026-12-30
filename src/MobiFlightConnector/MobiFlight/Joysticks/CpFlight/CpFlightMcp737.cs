using MobiFlight.Base;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Values;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// CPFlight MCP737 mode control panel (EL, NG or PRO) on a serial (USB) port or a TCP/IP connection. The model comes
    /// from the endpoint and selects the device description file. The panel is not a game controller: this class is
    /// the MobiFlight side of it and is built from three parts that do the panel work:
    /// <list type="bullet">
    /// <item><see cref="CpFlightConnection"/> owns the transport and the <see cref="MobiFlightCpFlight.Session.CpFlightSession"/>: it starts it, retries a failed connection and logs it.</item>
    /// <item><see cref="CpFlightInputMapper"/> turns keys, switch positions and knob values into the button and axis events MobiFlight expects.</item>
    /// <item><see cref="CpFlightOutputWriter"/> keeps the LED and display values the config wants and sends them once the panel is ready.</item>
    /// </list>
    /// The base class enumerates the devices of the joystick definition, takes the lock all three parts rely on, and raises
    /// the events outside that lock. The panel never lights a button LED itself: the config does.
    /// <para>
    /// Modules can be chained to the panel (EFIS panels, radios). They talk through the panel's connection, and each one is
    /// a MobiFlight controller of its own (<see cref="CpFlightModuleController"/>), so its buttons and axes are numbered on
    /// their own. This class finds out which modules there are, creates their controllers, and gives every message to the
    /// controller it belongs to.
    /// </para>
    /// </summary>
    internal class CpFlightMcp737 : CpFlightController
    {
        /// <summary>Every MobiFlight joystick definition made for a CPFlight panel starts with this ("CPFlight MCP737PRO").</summary>
        public const string DefinitionPrefix = CpFlightJoystickInfo.InstanceNamePrefix;

        /// <summary>The name of the joystick definition for a model, for example "CPFlight MCP737NG" for "MCP737NG".</summary>
        public static string DefinitionNameFor(string model) => CpFlightJoystickInfo.InstanceNameFor(model);

        /// <summary>True when the definition belongs to a CPFlight panel, so it is never matched against a DirectInput or HID device.</summary>
        public static bool IsCpFlightDefinition(string instanceName)
            => instanceName is not null && instanceName.StartsWith(DefinitionPrefix, StringComparison.Ordinal);

        private readonly CpFlightEndpoint endpoint;
        private readonly CpFlightConnection connection;

        // Every module this program can drive, the way to find its joystick definition, and the store of the offset values.
        private readonly IReadOnlyList<CpFlightModuleDevice> knownModules;
        private readonly Func<string, JoystickDefinition> findDefinition;
        private readonly CpFlightOffsetStore offsetStore;

        // The modules found on the chain, in the order of their ids. Only touched with the gate held.
        private readonly List<CpFlightModuleController> modules = [];

        // The modules found since the last update, which the owner has not been told about yet. Only touched with the gate held.
        private List<CpFlightModuleController> newModules = [];

        /// <summary>
        /// Chained modules were found and have a controller now. The owner either adds a controller to MobiFlight or shuts it
        /// down. Raised by <see cref="Update"/>, outside the lock.
        /// </summary>
        public event EventHandler<IReadOnlyList<CpFlightModuleController>> ModulesConnected;

        /// <summary>The panel entry this controller was made from (model, name, connection).</summary>
        internal CpFlightEndpoint Endpoint => endpoint;

        /// <summary>
        /// What the capture of this panel is doing, or null when the panel is not being captured. Safe to call from any
        /// thread: the capture writer has its own lock.
        /// </summary>
        internal CpFlightCaptureState GetCaptureState()
        {
            var capture = connection.Capture;
            if (capture is null) return null;

            return new CpFlightCaptureState(endpoint.Model, endpoint.Name, capture.IsActive, System.IO.Path.GetFileName(capture.FilePath));
        }

        // The windows whose BeforeTest outputs were set for a test or a knob step and whose AfterTest outputs are still to
        // be set (by display id). Only touched with the gate held.
        private readonly HashSet<string> preparedTestWindows = [];

        /// <summary>
        /// Resets the panel: any output test is ended first (so the test LEDs do not come back), then the session is
        /// ended with K999 and started again. The panel returns to its firmware defaults by itself, so the AfterTest
        /// outputs of a prepared window are not sent. Safe to call from any thread.
        /// </summary>
        internal void ResetPanel()
        {
            lock (gate)
            {
                if (shutdown) return;

                preparedTestWindows.Clear();
                EndTestAndFlush();
                connection.Reset();
                RequiresOutputUpdate = outputs.RequiresUpdate;
            }
        }

        /// <summary>
        /// Switches one LED for the guided output test, shows a test value in a window, or switches an output a window
        /// names in its BeforeTest or AfterTest list. Only plain LEDs of the device file are allowed for the LED test (see
        /// <see cref="CpFlightOutputTest"/>), and a LED goes back to what the config wanted when the test ends.
        /// </summary>
        /// <param name="outputId">The id of the output in the device file, or of a display when <paramref name="value"/> is given.</param>
        /// <param name="on">True to switch it on, false to switch it off. Ignored for a display.</param>
        /// <param name="value">For a display window: the test value to show (one of the display's <c>TestValues</c>); null for an output.</param>
        /// <param name="leaveAsIs">
        /// True for the "Windows for input tests" switches: any output a window names in BeforeTest or AfterTest (a window
        /// output or a LED such as V/S) is switched and stays as it is when the output test ends.
        /// </param>
        internal CpFlightTestOutputResult SetTestOutput(string outputId, bool on, string value = null, bool leaveAsIs = false)
        {
            lock (gate)
            {
                if (shutdown || !connection.IsReady) return CpFlightTestOutputResult.NotReady;

                if (value is not null)
                {
                    if (!CpFlightDisplayTest.TryGetCommand(device, outputId, value, out string displayCommand, out string command))
                        return CpFlightTestOutputResult.NotAllowed;

                    // The previous window's test is over: its AfterTest outputs are set, then this window's BeforeTest
                    // outputs (once per window, not once per value), then the value.
                    var display = device.FindDisplayById(outputId);
                    ClearOtherTestWindows(display.DisplayId);
                    var setFirst = PrepareTestWindow(display, includeStartValue: false);

                    outputs.SetTestDisplay(displayCommand, command);

                    var after = setFirst.Count == 0 ? string.Empty : $" (after setting {string.Join(", ", setFirst)})";
                    connection.NoteInCapture($"Output test: {outputId} shows {value}{after}.");
                    FlushOutputs();
                    return CpFlightTestOutputResult.Ok;
                }

                if (leaveAsIs)
                {
                    var switchable = CpFlightDisplayTest.IsSwitchable(device, outputId) ? device.FindOutput(outputId) : null;
                    if (switchable is null) return CpFlightTestOutputResult.NotAllowed;

                    outputs.QueueTestOutput(switchable, on ? 1 : 0);
                    connection.NoteInCapture($"Window output: {outputId} {(on ? "on" : "off")}.");
                    FlushOutputs();
                    return CpFlightTestOutputResult.Ok;
                }

                if (!CpFlightOutputTest.IsTestable(device, outputId)) return CpFlightTestOutputResult.NotAllowed;

                outputs.SetTestLed(outputId, on ? 1 : 0);
                connection.NoteInCapture($"Output test: {outputId} {(on ? "on" : "off")}.");
                FlushOutputs();
                return CpFlightTestOutputResult.Ok;
            }
        }

        /// <summary>
        /// Prepares or clears one display window for a step of the capture checklist. Preparing sets the outputs of the
        /// window's <c>BeforeTest</c> list (the V/S window and LED on) and writes its <c>StartValue</c>, so the window is
        /// on and shows something when the owner turns the knob; the window of an earlier step is cleared first. Clearing
        /// sets the outputs of its <c>AfterTest</c> list. A window with neither list does nothing.
        /// </summary>
        /// <param name="displayId">The id of the display in the device file.</param>
        /// <param name="prepare">True to prepare the window, false to clear it.</param>
        internal CpFlightTestOutputResult SetTestWindow(string displayId, bool prepare)
        {
            lock (gate)
            {
                if (shutdown || !connection.IsReady) return CpFlightTestOutputResult.NotReady;

                var display = device.FindDisplayById(displayId);
                if (display is null) return CpFlightTestOutputResult.NotAllowed;

                if (prepare)
                {
                    ClearOtherTestWindows(display.DisplayId);
                    var setFirst = PrepareTestWindow(display, includeStartValue: true);
                    connection.NoteInCapture($"Capture step: {displayId} prepared"
                        + (setFirst.Count == 0 ? string.Empty : $" (set {string.Join(", ", setFirst)})")
                        + (display.StartValue.Length == 0 ? string.Empty : $", start value {display.StartValue}") + ".");
                }
                else if (ClearTestWindow(display))
                {
                    connection.NoteInCapture($"Capture step: {displayId} cleared.");
                }

                FlushOutputs();
                return CpFlightTestOutputResult.Ok;
            }
        }

        // Sets the BeforeTest outputs of a window, in the order of the file, the first time the window is prepared, and
        // writes its StartValue when asked. Returns the ids of the outputs it set. Call with the gate held.
        private List<string> PrepareTestWindow(CpFlightDisplayInfo display, bool includeStartValue)
        {
            var setOutputs = new List<string>();

            if (preparedTestWindows.Add(display.DisplayId))
            {
                foreach (var requirement in display.BeforeTest)
                {
                    var required = device.FindOutput(requirement.OutputId);
                    if (required is null) continue;

                    outputs.QueueTestOutput(required, requirement.State);
                    setOutputs.Add(requirement.OutputId);
                }
            }

            if (includeStartValue && CpFlightDisplayTest.TryGetStartCommand(device, display.DisplayId, out string displayCommand, out string command))
            {
                outputs.SetTestDisplay(displayCommand, command);
            }

            return setOutputs;
        }

        // Sets the AfterTest outputs of a prepared window and forgets that it is prepared. False when it was not
        // prepared. Call with the gate held.
        private bool ClearTestWindow(CpFlightDisplayInfo display)
        {
            if (!preparedTestWindows.Remove(display.DisplayId)) return false;

            foreach (var requirement in display.AfterTest)
            {
                var required = device.FindOutput(requirement.OutputId);
                if (required is null) continue;

                outputs.QueueTestOutput(required, requirement.State);
            }

            return true;
        }

        // The window of an earlier step or test value is done once another window is tested. Call with the gate held.
        private void ClearOtherTestWindows(string keepDisplayId)
        {
            foreach (var displayId in preparedTestWindows.Where(id => id != keepDisplayId).ToList())
            {
                var display = device.FindDisplayById(displayId);
                if (display is not null) ClearTestWindow(display);
            }
        }

        /// <summary>
        /// Ends the guided output test and any prepared window: every LED the test switched goes back to what the config
        /// wanted, and the AfterTest outputs of each prepared window are set (the V/S window and LED off).
        /// </summary>
        internal void EndOutputTest()
        {
            lock (gate)
            {
                if (shutdown) return;

                ClearOtherTestWindows(keepDisplayId: string.Empty);
                EndTestAndFlush();
            }
        }

        // Puts the LEDs the output test touched back and sends that at once. The display windows keep their last test
        // value: the panel cannot be asked what they showed, so Reset panel (firmware defaults) or a config sets them.
        // What a window's AfterTest list says (the V/S window off) is queued before this by the caller.
        private void EndTestAndFlush()
        {
            outputs.EndTest();
            FlushOutputs();
        }

        /// <summary>
        /// Writes a note to the capture file of this panel. Returns false when the panel is not being captured or the
        /// capture has stopped, so the caller can tell the owner.
        /// </summary>
        internal bool AddCaptureMark(string text)
        {
            var capture = connection.Capture;
            if (capture is null || !capture.IsActive) return false;

            capture.Mark(text);
            return true;
        }

        /// <param name="offsetStore">
        /// The store shared by every CPFlight panel, owned by the joystick manager. Null means the panel's offset values
        /// are not kept (a model without values never sends any).
        /// </param>
        /// <param name="findDefinition">Finds the joystick definition of a module by its name; null means it is generated from the module's device file.</param>
        public CpFlightMcp737(JoystickDefinition definition, CpFlightEndpoint endpoint, CpFlightOffsetStore offsetStore = null,
            Func<string, JoystickDefinition> findDefinition = null)
            : this(definition, endpoint, CreateTransport(definition, endpoint), () => DateTime.UtcNow, offsetStore: offsetStore,
                  knownModules: CpFlightModuleDeviceCatalog.All, findDefinition: findDefinition)
        {
        }

        /// <summary>
        /// The serial port or the TCP/IP connection the endpoint describes. When the endpoint asks for a capture, the
        /// connection is wrapped so its traffic is also written to a capture file.
        /// </summary>
        private static ICpFlightTransport CreateTransport(JoystickDefinition definition, CpFlightEndpoint endpoint)
        {
            ArgumentNullException.ThrowIfNull(endpoint);

            var baudRate = CpFlightFamilyCatalog.FindModel(endpoint.Model)?.BaudRate ?? CpFlightFamilyModel.DefaultBaudRate;
            ICpFlightTransport transport = endpoint.Type == CpFlightEndpointType.Serial
                ? new CpFlightSerialTransport(
                    endpoint.Port,
                    text => Log.Instance.log($"{definition?.InstanceName ?? DefinitionNameFor(endpoint.Model)} ({endpoint.ConnectionText}): {text}", LogSeverity.Debug),
                    baudRate,
                    CpFlightDeviceCatalog.Find(endpoint.Model)?.Timing)
                : new CpFlightTcpTransport(
                    endpoint.Host,
                    endpoint.TcpPort,
                    TimeSpan.FromSeconds(endpoint.ConnectTimeoutSeconds),
                    text => Log.Instance.log($"{definition?.InstanceName ?? DefinitionNameFor(endpoint.Model)} ({endpoint.ConnectionText}): {text}", LogSeverity.Info));

            return endpoint.CaptureTraffic ? WrapForCapture(definition, endpoint, transport, baudRate) : transport;
        }

        /// <summary>
        /// Starts a capture file for the panel and wraps the transport so everything it sends and receives is copied to
        /// it. A capture that cannot be started is logged and the panel runs without it.
        /// </summary>
        private static ICpFlightTransport WrapForCapture(JoystickDefinition definition, CpFlightEndpoint endpoint, ICpFlightTransport transport, int baudRate)
        {
            try
            {
                var logName = $"{definition?.InstanceName ?? DefinitionNameFor(endpoint.Model)} ({endpoint.ConnectionText})";
                var capture = new CpFlightCaptureWriter(
                    CpFlightCaptureWriter.DefaultFolder,
                    () => DateTime.UtcNow,
                    text => Log.Instance.log($"{logName}: {text}", LogSeverity.Info));

                // The header names the way the panel is connected, never the COM port, host or address.
                var connection = endpoint.Type == CpFlightEndpointType.Serial ? $"serial, {baudRate} baud" : "TCP/IP";
                var version = typeof(CpFlightMcp737).Assembly.GetName().Version?.ToString() ?? "unknown version";

                if (!capture.Open(endpoint.Model, connection, version, endpoint.Name)) return transport;

                return CpFlightCapturingTransport.Wrap(transport, capture);
            }
            catch (Exception ex)
            {
                Log.Instance.log($"{definition?.InstanceName ?? DefinitionNameFor(endpoint.Model)}: the capture of {endpoint.ConnectionText} could not be set up and is off ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Warn);
                return transport;
            }
        }

        // Testing seam: tests supply a fake port and clock, and may supply the device description.
        // Without one, the description is looked up in the catalog of device files on disk.
        internal CpFlightMcp737(JoystickDefinition definition, CpFlightEndpoint endpoint, ICpFlightTransport transport, Func<DateTime> now,
            CpFlightDeviceDescription device = null, CpFlightOffsetStore offsetStore = null,
            IReadOnlyList<CpFlightModuleDevice> knownModules = null, Func<string, JoystickDefinition> findDefinition = null)
            : this(definition, endpoint, ResolveDevice(device, endpoint), transport, now, offsetStore, knownModules ?? [], findDefinition)
        {
        }

        private CpFlightMcp737(JoystickDefinition definition, CpFlightEndpoint endpoint, CpFlightDeviceDescription device, ICpFlightTransport transport,
            Func<DateTime> now, CpFlightOffsetStore offsetStore, IReadOnlyList<CpFlightModuleDevice> knownModules, Func<string, JoystickDefinition> findDefinition)
            : this(definition, endpoint, device, now, offsetStore, knownModules, findDefinition,
                  new CpFlightConnection(NameOf(definition, endpoint), endpoint, device, transport, now, command => FindModuleKey(knownModules, command),
                      message => FindModuleKnob(knownModules, message), message => FindModuleTextValue(knownModules, message)))
        {
        }

        private CpFlightMcp737(JoystickDefinition definition, CpFlightEndpoint endpoint, CpFlightDeviceDescription device, Func<DateTime> now,
            CpFlightOffsetStore offsetStore, IReadOnlyList<CpFlightModuleDevice> knownModules, Func<string, JoystickDefinition> findDefinition, CpFlightConnection connection)
            : base(definition, NameOf(definition, endpoint), endpoint.ControllerSerial, endpoint.ConnectionText, device, connection, new Lock(), now)
        {
            this.endpoint = endpoint;
            this.connection = connection;
            this.knownModules = knownModules;
            this.offsetStore = offsetStore;
            this.findDefinition = findDefinition;

            connection.ModulesReported += OnModulesReported;
            connection.KeyReceived += OnKeyReceived;
            connection.ValueReceived += OnValueReceived;
            connection.StateDump += inputs.OnStateDump;

            offsetStore?.DeclareValuesOf(device);
            connection.OffsetValueReceived += OnOffsetValueReceived;
        }

        private static string NameOf(JoystickDefinition definition, CpFlightEndpoint endpoint)
            => definition?.InstanceName ?? DefinitionNameFor(endpoint.Model);

        private static CpFlightDeviceDescription ResolveDevice(CpFlightDeviceDescription device, CpFlightEndpoint endpoint)
        {
            ArgumentNullException.ThrowIfNull(endpoint);

            return device ?? CpFlightDeviceCatalog.Find(endpoint.Model)
                ?? throw new InvalidOperationException(
                    $"No device description for {endpoint.Model} was found. " +
                    $"Expected a {CpFlightDeviceDescriptionLoader.FilePattern} file below the '{CpFlightDeviceCatalog.DefaultFolder}' folder. " +
                    string.Join(" ", CpFlightDeviceCatalog.Problems));
        }

        // A finished value goes to the panel or module whose device file has it, and into the shared store. The module comes
        // first, because finding it declares its offsets there. The store reports a problem (an undeclared offset, a wrong
        // size) once through its own callback.
        private void OnOffsetValueReceived(object sender, CpFlightOffsetValueEventArgs e)
        {
            var target = device.FindValueAt(e.Offset, e.Size) is null
                ? FindModuleFor($"E0{e.Offset:X4}{e.Size}", description => description.FindValueAt(e.Offset, e.Size) is not null)
                : null;
            (target?.Inputs ?? inputs).OnOffsetValueReceived(sender, e);

            offsetStore?.Write(e.Offset, e.Size, e.Value);
        }

        // The key of any known module with this command, whether or not that module was found on this chain.
        private static CpFlightKeyInfo FindModuleKey(IReadOnlyList<CpFlightModuleDevice> knownModules, string command)
            => knownModules.Select(known => known.Device.FindKey(command)).FirstOrDefault(key => key is not null);

        // The position knob of any known module that sent this message, whether or not that module was found on this chain.
        private static CpFlightEncoderInfo FindModuleKnob(IReadOnlyList<CpFlightModuleDevice> knownModules, string message)
            => knownModules.Select(known => known.Device.FindPositionKnob(message)).FirstOrDefault(knob => knob is not null);

        // The plain number of any known module that this message carries, whether or not that module was found on this chain.
        private static CpFlightValueInfo FindModuleTextValue(IReadOnlyList<CpFlightModuleDevice> knownModules, string message)
            => knownModules.Select(known => known.Device.FindTextValueIn(message)).FirstOrDefault(value => value is not null);

        // The panel listed its modules, before it sends the first switch position. The gate is held.
        private void OnModulesReported(object sender, EventArgs e)
        {
            var withoutFile = new List<string>();
            foreach (var reported in connection.ReportedModules.ActiveModules)
            {
                var controllers = ControllersOf(reported.Id);
                if (controllers.Count == 0)
                {
                    withoutFile.Add(reported.Id);
                    continue;
                }

                controllers.ForEach(known => AddModule(known, "the panel lists it"));
            }

            if (withoutFile.Count > 0)
            {
                Log.Instance.log($"{Name}: these connected modules are not supported yet: {string.Join(", ", withoutFile)}.", LogSeverity.Info);
            }
        }

        // One entry for each device file of the module that can be a controller; none when the module has no usable file.
        private List<CpFlightModuleDevice> ControllersOf(string moduleId)
            => knownModules.Where(known => known.Module.Id == moduleId && known.Device.Joystick is not null).ToList();

        // Creates the controller of a module, unless it has one. The owner is told on the way out of the update. The gate is held.
        private void AddModule(CpFlightModuleDevice known, string reason)
        {
            if (modules.Any(module => module.ModuleId == known.Id)) return;

            try
            {
                var definition = findDefinition?.Invoke(known.Device.Joystick.InstanceName) ?? CpFlightJoystickDefinitionBuilder.Build(known.Device);
                var module = new CpFlightModuleController(definition, known, endpoint, connection, gate, now);
                offsetStore?.DeclareValuesOf(known.Device);

                modules.Add(module);
                modules.Sort((first, second) => string.CompareOrdinal(first.ModuleId, second.ModuleId));
                newModules.Add(module);
                Log.Instance.log($"{Name}: module {module.ModuleId} is connected ({reason}): {module.Name}.", LogSeverity.Info);
            }
            catch (Exception ex)
            {
                // The panel and its other modules go on without this one.
                Log.Instance.log($"{Name}: module {known.Id} cannot be used ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Error);
            }
        }

        // A key of the panel itself goes to the panel, a key of a module to that module. A key that nobody has ends up at
        // the panel, which logs it.
        private void OnKeyReceived(object sender, CpFlightKeyEventArgs e)
        {
            var target = device.FindKey(e.Command) is null ? FindModuleFor(e.Command, description => description.FindKey(e.Command) is not null) : null;
            (target?.Inputs ?? inputs).OnKeyReceived(sender, e);
        }

        private void OnValueReceived(object sender, CpFlightValueEventArgs e)
        {
            var target = device.ReportsValue(e.Command) ? null : FindModuleFor(e.Command, description => description.ReportsValue(e.Command));
            (target?.Inputs ?? inputs).OnValueReceived(sender, e);
        }

        /// <summary>
        /// The module a message belongs to. Two EFIS panels send the same command for some buttons, so nobody can tell which
        /// one was pressed: the first connected module takes it, and the button fires once.
        /// <para>
        /// A module does not always appear in the list of the panel (an audio panel was missing in a real capture). When a
        /// message comes that only one known module sends, that module must be there, so it is added now. A module that shares its
        /// messages with one we have no file for is the exception (<c>DetectByMessage</c> in the module table).
        /// </para>
        /// </summary>
        private CpFlightModuleController FindModuleFor(string command, Func<CpFlightDeviceDescription, bool> handles)
        {
            var connected = modules.FirstOrDefault(module => module.IsInUse && handles(module.Description));
            if (connected is not null) return connected;

            var senders = knownModules.Where(known => known.Device.Joystick is not null && handles(known.Device)).ToList();
            if (senders.Count != 1 || !senders[0].Module.DetectByMessage) return null;

            // All controllers of the module, also those whose messages did not come yet.
            ControllersOf(senders[0].Module.Id).ForEach(known => AddModule(known, $"it sent {command}"));
            return modules.FirstOrDefault(module => module.IsInUse && module.ModuleId == senders[0].Id);
        }

        public override void Connect(IntPtr handle)
        {
            lock (gate)
            {
                EnumerateOnce();
                connection.Start();
            }
        }

        protected override void PollPanel()
        {
            connection.EnsureStarted();
            connection.Poll();
        }

        public override void Update()
        {
            base.Update();

            List<CpFlightModuleController> connected;
            lock (gate)
            {
                if (shutdown || newModules.Count == 0) return;

                connected = newModules;
                newModules = [];
            }

            // Outside the lock, because the owner adds the controllers to MobiFlight, which may call back into this one.
            try
            {
                ModulesConnected?.Invoke(this, connected);
            }
            catch (Exception ex)
            {
                Log.Instance.log($"{Name}: adding the connected modules failed ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Error);
            }
        }

        public override void Shutdown()
        {
            lock (gate)
            {
                shutdown = true;
                connection.Shutdown();
            }

            base.Shutdown();
        }
    }
}
