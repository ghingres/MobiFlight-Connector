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
    internal class CpFlightMcp737 : CpFlightController, ICpFlightPanel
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
        public CpFlightEndpoint Endpoint => endpoint;

        /// <summary>
        /// What the capture of this panel is doing, or null when the panel is not being captured. Safe to call from any
        /// thread: the capture writer has its own lock.
        /// </summary>
        public CpFlightCaptureState GetCaptureState()
        {
            var capture = connection.Capture;
            if (capture is null) return null;

            // The gate covers the module list, which grows while the panel is polled.
            lock (gate)
            {
                var connected = modules.Where(module => module.IsInUse)
                    .Select(module => new CpFlightCaptureModule(module.ModuleId, module.Name)).ToList();
                return new CpFlightCaptureState(endpoint.Model, endpoint.Name, capture.IsActive, System.IO.Path.GetFileName(capture.FilePath), connected);
            }
        }

        /// <summary>
        /// The controller the guided output test talks to: the panel itself, or one of the modules chained to it. Safe to
        /// call from any thread.
        /// </summary>
        /// <param name="moduleId">The id of the module's controller, for example "EFI1"; null or empty for the panel itself.</param>
        /// <returns>Null when no such module is connected.</returns>
        internal CpFlightController FindTestTarget(string moduleId)
        {
            if (string.IsNullOrEmpty(moduleId)) return this;

            lock (gate)
            {
                return modules.FirstOrDefault(module => module.IsInUse && module.ModuleId == moduleId);
            }
        }

        /// <summary>
        /// Resets the panel: any output test is ended first (so the test LEDs do not come back), then the session is
        /// ended with K999 and started again. The panel returns to its firmware defaults by itself, so the AfterTest
        /// outputs of a prepared window are not sent. The modules share the session, so their tests end too. Safe to call from any thread.
        /// </summary>
        public void ResetPanel()
        {
            lock (gate)
            {
                if (shutdown) return;

                AbandonOutputTest();
                modules.ForEach(module => module.AbandonOutputTest());
                connection.Reset();
                RequiresOutputUpdate = outputs.RequiresUpdate;
            }
        }

        /// <summary>
        /// Writes a note to the capture file of this panel. Returns false when the panel is not being captured or the
        /// capture has stopped, so the caller can tell the owner.
        /// </summary>
        public bool AddCaptureMark(string text)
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
            : this(definition, endpoint, CpFlightTransportFactory.Create(definition, endpoint), () => DateTime.UtcNow, offsetStore: offsetStore,
                  knownModules: CpFlightModuleDeviceCatalog.All, findDefinition: findDefinition)
        {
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
