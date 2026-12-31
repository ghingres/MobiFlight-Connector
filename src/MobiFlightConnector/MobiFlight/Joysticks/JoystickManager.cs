using HidSharp;
using MobiFlight.BrowserMessages;
using MobiFlight.Controllers;
using MobiFlight.Joysticks;
using MobiFlight.Joysticks.Cdu;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Values;
using Newtonsoft.Json;
using SharpDX.DirectInput;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Timers;
using WebSocketSharp.Server;

namespace MobiFlight
{
    public class JoystickManager
    {
        // Set to true if any errors occurred when loading the definition files.
        // Used as part of the unit test automation to determine if the checked-in
        // JSON files are valid.
        public bool LoadingError = false;

        private static readonly SharpDX.DirectInput.DeviceType[] SupportedDeviceTypes =
        {
            SharpDX.DirectInput.DeviceType.Joystick,
            SharpDX.DirectInput.DeviceType.Gamepad,
            SharpDX.DirectInput.DeviceType.Driving,
            SharpDX.DirectInput.DeviceType.Flight,
            SharpDX.DirectInput.DeviceType.FirstPerson,
            SharpDX.DirectInput.DeviceType.Supplemental
        };

        public readonly List<JoystickDefinition> Definitions = new List<JoystickDefinition>();
        public event EventHandler Connected;
        public event ButtonEventHandler OnButtonPressed;
        private readonly Timer PollTimer = new Timer();

        /// <summary>Produces HOLD/REPEAT/LONG_RELEASE from joysticks' raw PRESS/RELEASE events.</summary>
        private readonly SyntheticButtonEventGenerator VirtualButtonEvents = new SyntheticButtonEventGenerator();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Joystick> Joysticks = new System.Collections.Concurrent.ConcurrentDictionary<string, Joystick>();
        private readonly List<Joystick> ExcludedJoysticks = new List<Joystick>();

        // The last value of every offset that a CPFlight panel reports (radio frequencies and so on), shared by all CPFlight
        // panels. Its problems (an undeclared offset, two device files that disagree) are logged once each.
        private readonly CpFlightOffsetStore cpFlightOffsetStore =
            new(problem => Log.Instance.log($"CPFlight values: {problem}", LogSeverity.Warn));

        /// <summary>
        /// Forgets every value the CPFlight panels reported at their offsets. The offsets stay declared and no change
        /// is raised; the next value a panel sends counts as a change again.
        /// </summary>
        public void ClearCpFlightValues() => cpFlightOffsetStore.Clear();

        /// <summary>
        /// The capture state of every running CPFlight panel that is being captured. Panels that are not captured, are
        /// disabled or are not running do not appear.
        /// </summary>
        public List<CpFlightCaptureState> GetCpFlightCaptures()
            => Joysticks.Values
                .OfType<ICpFlightPanel>()
                .Select(panel => panel.GetCaptureState())
                .Where(state => state is not null)
                .ToList();

        private ICpFlightPanel FindCpFlightPanel(string model, string name)
            => Joysticks.Values
                .OfType<ICpFlightPanel>()
                .FirstOrDefault(candidate => candidate.Endpoint.Model == model && candidate.Endpoint.Name == name);

        // The guided output test drives the LEDs and windows of a mode control panel; a CDU has none of these.
        // A module chained to the panel is tested through the panel it is connected to.
        private CpFlightController FindCpFlightTestTarget(string model, string name, string moduleId)
            => (FindCpFlightPanel(model, name) as CpFlightMcp737)?.FindTestTarget(moduleId);

        /// <summary>
        /// Resets the CPFlight panel with this model and name: its session is ended (K999) and started again.
        /// </summary>
        /// <returns>False when no such panel is running.</returns>
        public bool ResetCpFlightPanel(string model, string name)
        {
            var panel = FindCpFlightPanel(model, name);
            if (panel is null) return false;

            panel.ResetPanel();
            return true;
        }

        /// <summary>
        /// Lets every CPFlight panel and module send its switch positions again, shortly after the simulator connected or loaded an
        /// aircraft. Only call it while a config runs; <see cref="Stop"/> drops what is still waiting.
        /// </summary>
        public void ScheduleCpFlightSwitchResend()
        {
            foreach (var controller in Joysticks.Values.OfType<CpFlightController>())
            {
                controller.ScheduleSwitchResend();
            }
        }

        /// <summary>Switches one LED of a CPFlight panel, or of a module chained to it, for the guided output test.</summary>
        /// <param name="moduleId">The id of the module, for example "ASP1"; null or empty for the panel itself. The same goes for the methods below.</param>
        public CpFlightTestOutputResult SetCpFlightTestOutput(string model, string name, string outputId, bool on, string value = null, bool leaveAsIs = false, string moduleId = null)
            => FindCpFlightTestTarget(model, name, moduleId)?.SetTestOutput(outputId, on, value, leaveAsIs) ?? CpFlightTestOutputResult.NoPanel;

        /// <summary>Prepares (BeforeTest and StartValue) or clears (AfterTest) one display window of a CPFlight panel for a capture step.</summary>
        public CpFlightTestOutputResult PrepareCpFlightWindow(string model, string name, string displayId, bool prepare, string moduleId = null)
            => FindCpFlightTestTarget(model, name, moduleId)?.SetTestWindow(displayId, prepare) ?? CpFlightTestOutputResult.NoPanel;

        /// <summary>Ends the guided output test of a CPFlight panel; the LEDs it switched go back to what the config wanted.</summary>
        public void EndCpFlightOutputTest(string model, string name, string moduleId = null) => FindCpFlightTestTarget(model, name, moduleId)?.EndOutputTest();

        /// <summary>
        /// Adds a note to the capture file of the CPFlight panel with this model and name.
        /// </summary>
        /// <returns>False when no such panel is running with a capture that is still writing.</returns>
        public bool AddCpFlightCaptureMark(string model, string name, string text)
        {
            var panel = FindCpFlightPanel(model, name);

            return panel is not null && panel.AddCaptureMark(text);
        }
        private IntPtr Handle;

        // Websocket Server on port 8320, not yet started
        WebSocketServer WSServer = new WebSocketServer(System.Net.IPAddress.Loopback, 8320);

        // Fans the CDU websocket paths this server hosts out to every device registered
        // on each one (e.g. a Winwing CDU and a MOZA MCDU sharing the same seat path).
        readonly ICduWebsocketHub CduHub;

        private readonly ControllerSettingsStore controllerSettings;

        public JoystickManager() : this(ControllerSettingsStore.Default)
        {
        }

        public JoystickManager(ControllerSettingsStore controllerSettings)
        {
            ArgumentNullException.ThrowIfNull(controllerSettings);
            this.controllerSettings = controllerSettings;

            CduHub = new CduWebsocketHub(WSServer);
            PollTimer.Interval = 20;
            PollTimer.Elapsed += PollTimer_Tick;
            MobiFlight.Joysticks.ControllerDefinitionMigrator.MigrateJoysticks();
            LoadDefinitions();

            VirtualButtonEvents.OnSyntheticEvent += (s, e) => OnButtonPressed?.Invoke(s, e);
        }

        /// <summary>
        /// Finds a JoystickDefinition by the device's instance name.
        /// </summary>
        /// <param name="instanceName">The instance name of the device.</param>
        /// <returns>The first definition matching the instanceMae, or null if none found.</returns>
        private JoystickDefinition GetDefinitionByInstanceName(String instanceName)
        {
            return Definitions.Find(definition => definition.InstanceName == instanceName);
        }

        /// <summary>
        /// Finds a JoystickDefinition by the device's vendor and product id.
        /// </summary>
        /// <param name="vendorId">The vendor id of the device.</param>
        /// <param name="productId">The product id of the device.</param>
        /// <returns>The first definition matching the product id, or null if none found.</returns>
        private JoystickDefinition GetDefinitionByProductId(int vendorId, int productId)
        {
            // The CPFlight panels share a generic FTDI id with other serial devices; they are never DirectInput or HID controllers.
            return Definitions.Find(def =>
                def.ProductId == productId &&
                def.VendorId == vendorId &&
                !CpFlightMcp737.IsCpFlightDefinition(def.InstanceName));
        }

        /// <summary>
        /// Loads all joystick definitions from disk and adds the ones generated from the CPFlight device files.
        /// </summary>
        public void LoadDefinitions()
        {
            var jsonFiles = Directory.GetFiles("Joysticks", "*.joystick.json", SearchOption.AllDirectories);
            var schemaFilePath = "Joysticks/mfjoystick.schema.json";

            var sourceFiles = new Dictionary<JoystickDefinition, string>();

            var rawDefinitions = JsonBackedObject.LoadDefinitions<JoystickDefinition>(
                jsonFiles,
                schemaFilePath,
                onSuccess: (joystick, definitionFile) =>
                {
                    sourceFiles[joystick] = definitionFile;
                    Log.Instance.log($"Loaded joystick definition for {joystick.InstanceName}", LogSeverity.Debug);
                },
                onError: () => LoadingError = true
            );

            // now we have a symmetry with the MidiBoardManager
            Definitions.Clear();
            Definitions.AddRange(rawDefinitions);
            AddCpFlightDefinitions(sourceFiles);

            MessageExchange.Instance.Publish(Definitions);
        }

        /// <summary>
        /// Adds the definitions generated from the CPFlight device files, in memory only. A failure is logged and leaves
        /// the definitions from disk as they are.
        /// </summary>
        /// <param name="sourceFiles">The file each definition in <see cref="Definitions"/> was loaded from.</param>
        private void AddCpFlightDefinitions(IReadOnlyDictionary<JoystickDefinition, string> sourceFiles)
        {
            try
            {
                var devices = CpFlightDeviceCatalog.All.Concat(CpFlightModuleDeviceCatalog.All.Select(module => module.Device));
                CpFlightJoystickDefinitions.AddTo(Definitions, sourceFiles, devices, Log.Instance.log);

                // A device file that was skipped has no definition, so its panel cannot connect: say why.
                foreach (var problem in CpFlightDeviceCatalog.Problems.Concat(CpFlightModuleDeviceCatalog.Problems))
                {
                    Log.Instance.log($"CPFlight device file: {problem}", LogSeverity.Warn);
                }
            }
            catch (Exception ex)
            {
                Log.Instance.log($"Error generating the CPFlight joystick definitions: {ex.Message}", LogSeverity.Error);
            }
        }

        public string MapDeviceNameToLabel(string boardName, string deviceName)
        {
            var definition = Definitions.Find(def => def.InstanceName == boardName);
            return definition?.MapDeviceNameToLabel(deviceName) ?? deviceName;
        }

        public bool JoysticksConnected()
        {
            return Joysticks.Count > 0;
        }

        private void PollTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                lock (Joysticks)
                {
                    foreach (Joystick js in Joysticks.Values)
                    {
                        try
                        {
                            js?.Update();
                        }
                        catch (Exception ex)
                        {
                            Log.Instance.log($"An exception occurred during joystick update for {js.Name}: {ex.Message}", LogSeverity.Error);
                        }
                    }
                }
            }
            catch (InvalidOperationException)
            {
                // this exception is thrown when a joystick is disconnected and removed from the list of joysticks
            }
            catch (Exception ex)
            {
                // something else has happened
                Log.Instance.log($"An exception occurred during update {ex.Message}", LogSeverity.Error);
            }
        }

        public void Startup()
        {
            PollTimer.Start();
        }

        public void Shutdown()
        {
            PollTimer.Stop();
            VirtualButtonEvents.Stop();
            foreach (var js in Joysticks.Values)
            {
                // One controller that fails to shut down must not leave the others, the lists and the websocket running.
                try
                {
                    js.Shutdown();
                }
                catch (Exception ex)
                {
                    Log.Instance.log($"Error shutting down controller {js.Name}: {ex.Message}", LogSeverity.Error);
                }
            }
            Joysticks.Clear();
            ExcludedJoysticks.Clear();
            if (WSServer.IsListening)
            {
                WSServer.Stop();
            }
        }

        public void Stop()
        {
            VirtualButtonEvents.Stop();
            foreach (var j in Joysticks.Values)
            {
                // Not in the panel's OnStop: Joystick.Stop skips that when nothing was sent to the panel.
                (j as CpFlightController)?.CancelSwitchResend();
                j.Stop();
            }
        }

        /// <summary>
        /// Returns the list of Joysticks sorted by name
        /// </summary>
        /// <returns>List of currently connected joysticks</returns>
        public virtual List<Joystick> GetJoysticks()
        {
            return Joysticks.Values.OrderBy(j => j.Name).ToList();
        }

        public List<Joystick> GetExcludedJoysticks()
        {
            return ExcludedJoysticks;
        }

        public void SetHandle(IntPtr handle)
        {
            Handle = handle;
        }

        public async void Connect()
        {
            Joysticks?.Clear();
            ExcludedJoysticks?.Clear();

            await ConnectDirectInputControllers().ConfigureAwait(false);
            ConnectHidControllers();
            ConnectCpFlightControllers();

            if (JoysticksConnected())
            {
                Connected?.Invoke(this, null);
            }
        }

        private async Task ConnectDirectInputControllers()
        {
            try
            {
                var di = new SharpDX.DirectInput.DirectInput();

                List<string> settingsExcludedJoysticks = JsonConvert.DeserializeObject<List<string>>(Properties.Settings.Default.ExcludedJoysticks);

                // make this next call async so that it doesn't block the UI
                var devices = await Task.Run(() => di.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly).ToList())
                    .ConfigureAwait(false);

                devices.ForEach(d =>
                {
                    try
                    {
                        Log.Instance.log($"Found attached DirectInput controller: {d.InstanceName} Type: {d.Type} SubType: {d.Subtype}.", LogSeverity.Debug);

                        if (!SupportedDeviceTypes.Contains(d.Type))
                        {
                            Log.Instance.log($"Skipping unsupported controller: {d.InstanceName} Type: {d.Type} SubType: {d.Subtype}.", LogSeverity.Debug);
                            return;
                        }

                        // Check if this device should be handled later as an HID controller
                        if (HidControllerFactory.CanCreate(d.InstanceName))
                        {
                            return;
                        }

                        var diJoystick = new SharpDX.DirectInput.Joystick(di, d.InstanceGuid);
                        var productId = diJoystick.Properties.ProductId;
                        var vendorId = diJoystick.Properties.VendorId;

                        // Get the product name (handles special cases like VKB)
                        string productName = ControllerFactory.GetProductName(d, diJoystick, vendorId);

                        // Get the appropriate definition for this device
                        JoystickDefinition definition = GetJoystickDefinition(d.InstanceName, productName, vendorId, productId);

                        // Use factory to create appropriate controller instance
                        var js = ControllerFactory.Create(d, diJoystick, vendorId, productId, definition, CduHub);

                        // If factory returns null, create a standard Joystick
                        if (js == null)
                        {
                            js = new Joystick(diJoystick, definition);
                        }

                        if (!HasAxisOrButtons(js))
                        {
                            Log.Instance.log($"Skipping controller with no buttons or axis: {d.InstanceName}.", LogSeverity.Debug);
                            return;
                        }

                        // Check against exclusion list
                        if (TryExcludeJoystick(js, settingsExcludedJoysticks))
                        {
                            return;
                        }

                        if (Joysticks.ContainsKey(js.Serial))
                        {
                            Log.Instance.log(
                                $"Error adding DirectInput controller: {d.InstanceName} / {js.Serial}. Likely Joystick Serial conflict.",
                                LogSeverity.Error
                            );
                            return;
                        }

                        Log.Instance.log($"Adding attached controller: {d.InstanceName}", LogSeverity.Info);
                        Log.Instance.log($"Controller info: {d.InstanceName} / {js.Serial} (VID: {vendorId:X4} PID: {productId:X4}) - #Buttons: {js.Capabilities.ButtonCount} #Axis: {js.Capabilities.AxeCount}", LogSeverity.Debug);

                        js.Connect(Handle);
                        js.OnButtonPressed += Js_OnButtonPressed;
                        js.OnDisconnected += Js_OnDisconnected;

                        Joysticks[js.Serial] = js;
                    }
                    catch (Exception ex)
                    {
                        Log.Instance.log($"Error connecting DirectInput controller {d.InstanceName}: {ex.Message}", LogSeverity.Error);
                    }
                });
            }
            catch (Exception ex)
            {
                Log.Instance.log($"Error enumerating DirectInput controllers: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>
        /// Gets the appropriate JoystickDefinition for a device.
        /// </summary>
        private JoystickDefinition GetJoystickDefinition(string instanceName, string productName, int vendorId, int productId)
        {
            // Octavi/IFR1 devices: statically set to Octavi
            if (instanceName == "Octavi" || instanceName == "IFR1")
            {
                return GetDefinitionByInstanceName("Octavi");
            }

            // Try to get definition by product name first, then by product ID
            return GetDefinitionByInstanceName(productName) ?? GetDefinitionByProductId(vendorId, productId);
        }
        /// <summary>Adds the joystick to the exclusion list if the user disabled it. Returns true when excluded.</summary>
        /// <param name="legacyExcludedJoysticks">Name-based exclusions of older versions, migrated on first sight.</param>
        internal bool TryExcludeJoystick(Joystick joystick, List<string> legacyExcludedJoysticks)
        {
            var isEnabled = controllerSettings.RegisterDetectedController(joystick.Serial, joystick.Name, Controllers.ControllerType.Joystick, legacyExcludedJoysticks);
            if (isEnabled) return false;

            Log.Instance.log($"Ignore attached joystick controller: {joystick.Name}.", LogSeverity.Info);
            ExcludedJoysticks.Add(joystick);
            return true;
        }

        private void ConnectHidControllers()
        {
            try
            {
                var allHidDevices = DeviceList.Local.GetHidDevices().ToList();
                Log.Instance.log($"Found {allHidDevices.Count} HID controllers", LogSeverity.Debug);
                List<string> settingsExcludedJoysticks = JsonConvert.DeserializeObject<List<string>>(Properties.Settings.Default.ExcludedJoysticks);

                allHidDevices.ForEach(hidDevice =>
                {
                    try
                    {
                        var vendorId = hidDevice.VendorID;
                        var productId = hidDevice.ProductID;

                        // Get the appropriate definition for this device, and skip if none found
                        var definition = GetDefinitionByProductId(vendorId, productId);
                        if (definition == null) return;

                        string serial;
                        try
                        {
                            serial = hidDevice.GetSerialNumber();
                        }
                        catch (Exception ex)
                        {
                            Log.Instance.log($"No serial number found. Using static fallback serial for HID controller {hidDevice.GetFriendlyName()}: {ex.Message}", LogSeverity.Info);
                            serial = null;
                        }

                        var joystick = HidControllerFactory.Create(serial, definition, CduHub);
                        if (joystick == null) return;

                        if (TryExcludeJoystick(joystick, settingsExcludedJoysticks))
                        {
                            return;
                        }

                        if (Joysticks.ContainsKey(joystick.Serial))
                        {
                            Log.Instance.log(
                                $"Error adding HID controller: {definition.InstanceName} / {joystick.Serial}. A Joystick Serial conflict.",
                                LogSeverity.Error
                            );
                            return;
                        }

                        Log.Instance.log($"Adding attached HID controller: {definition.InstanceName}", LogSeverity.Info);
                        Log.Instance.log($"Controller info: {definition.InstanceName} / {joystick.Serial} (VID: {vendorId:X4} PID: {productId:X4})", LogSeverity.Debug);

                        joystick.Connect(new IntPtr());
                        joystick.OnButtonPressed += Js_OnButtonPressed;
                        joystick.OnDisconnected += Js_OnDisconnected;

                        Joysticks[joystick.Serial] = joystick;
                    }
                    catch (Exception ex)
                    {
                        Log.Instance.log($"Error connecting HID controller {hidDevice.GetFriendlyName()}: {ex.Message}", LogSeverity.Error);
                    }
                });
            }
            catch (Exception ex)
            {
                Log.Instance.log($"Error enumerating HID controllers: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>Connects the CPFlight panels the user configured (serial ports, see CpFlightSettings).</summary>
        private void ConnectCpFlightControllers()
        {
            try
            {
                List<string> excludedJoysticks = JsonConvert.DeserializeObject<List<string>>(Properties.Settings.Default.ExcludedJoysticks);
                foreach (var endpoint in CpFlightSettings.GetConnectableEndpoints())
                {
                    // AddCpFlightController logs its own failure, so one bad panel does not stop the ones after it.
                    AddCpFlightController(endpoint, excludedJoysticks);
                }

                // A panel the user added but that cannot be connected says why, instead of staying silent.
                foreach (var skipped in CpFlightSettings.GetSkippedEndpoints())
                {
                    Log.Instance.log($"CPFlight panel {skipped.Endpoint} was not connected: {skipped.Reason}", LogSeverity.Info);
                }
            }
            catch (Exception ex)
            {
                Log.Instance.log($"Error connecting CPFlight devices: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>Connects a panel found by the CPFlight auto-detection after the joysticks were started.</summary>
        public void ConnectCpFlightEndpoint(CpFlightEndpoint endpoint)
        {
            if (!Properties.Settings.Default.EnableJoystickSupport) return;

            try
            {
                List<string> excludedJoysticks = JsonConvert.DeserializeObject<List<string>>(Properties.Settings.Default.ExcludedJoysticks);
                if (!AddCpFlightController(endpoint, excludedJoysticks)) return;

                // The poll timer only runs once a controller is connected.
                Startup();
                Connected?.Invoke(this, null);
            }
            catch (Exception ex)
            {
                // Called from the auto-detection on a background thread; the panel stays stored and connects at the next start.
                Log.Instance.log($"Error connecting CPFlight panel {endpoint}: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>
        /// Creates and connects the controller of one panel. Returns false, after logging why, when the panel could not
        /// be added; it never throws, so the panels after a bad one still connect.
        /// </summary>
        private bool AddCpFlightController(CpFlightEndpoint endpoint, List<string> excludedJoysticks)
        {
            CpFlightController joystick = null;
            var isRegistered = false;

            try
            {
                // A model with sides has a definition for each; a model without a device file fails below, with the reason.
                var device = CpFlightDeviceCatalog.Find(endpoint.Model, endpoint.Side);
                var definitionName = device?.Joystick?.InstanceName ?? CpFlightMcp737.DefinitionNameFor(endpoint.Model);
                var definition = GetDefinitionByInstanceName(definitionName);
                if (definition == null)
                {
                    Log.Instance.log($"No joystick definition found for {definitionName}.", LogSeverity.Error);
                    return false;
                }

                // The constructor throws when the model has no device file or the connection settings are unusable.
                joystick = device?.Cdu is null
                    ? new CpFlightMcp737(definition, endpoint, cpFlightOffsetStore, GetDefinitionByInstanceName)
                    : new CpFlightCdu737Pro(definition, endpoint, device, CduHub);
                if (TryExcludeJoystick(joystick, excludedJoysticks))
                {
                    return false;
                }

                if (!Joysticks.TryAdd(joystick.Serial, joystick))
                {
                    Log.Instance.log(
                        $"Error adding CPFlight controller: {endpoint} / {joystick.Serial}. Likely Joystick Serial conflict.",
                        LogSeverity.Error
                    );
                    return false;
                }

                isRegistered = true;

                Log.Instance.log($"Adding CPFlight controller: {definition.InstanceName} on {endpoint.ConnectionText}", LogSeverity.Info);
                joystick.OnButtonPressed += Js_OnButtonPressed;
                joystick.OnDisconnected += Js_OnDisconnected;
                if (joystick is CpFlightMcp737 panel) panel.ModulesConnected += CpFlightPanel_ModulesConnected;
                joystick.Connect(Handle);
                return true;
            }
            catch (Exception ex)
            {
                Log.Instance.log($"Error adding CPFlight controller {endpoint}: {ex.Message}", LogSeverity.Error);
                RemoveFailedCpFlightController(joystick, isRegistered);
                return false;
            }
        }

        /// <summary>
        /// A CPFlight panel found modules chained to it, some seconds after it was connected itself. Each one joins the
        /// joysticks as a controller of its own. Raised from the poll timer.
        /// </summary>
        private void CpFlightPanel_ModulesConnected(object sender, IReadOnlyList<CpFlightModuleController> modules)
        {
            // The joysticks were shut down while the panel was still being polled.
            if (sender is not CpFlightMcp737 panel || !Joysticks.ContainsKey(panel.Serial)) return;

            AddCpFlightModules(modules);

            // Also when every module is switched off: the user interface lists those too.
            Connected?.Invoke(this, null);
        }

        /// <summary>Adds the controllers of chained modules. One that is switched off or fails is shut down, and the others still follow.</summary>
        /// <returns>The number of controllers added.</returns>
        internal int AddCpFlightModules(IReadOnlyList<CpFlightModuleController> modules)
        {
            var added = 0;
            foreach (var module in modules)
            {
                try
                {
                    var excludedJoysticks = JsonConvert.DeserializeObject<List<string>>(Properties.Settings.Default.ExcludedJoysticks);
                    if (TryExcludeJoystick(module, excludedJoysticks))
                    {
                        // The panel stops giving it messages, so a shared button goes to the next module.
                        module.Shutdown();
                        continue;
                    }

                    if (!Joysticks.TryAdd(module.Serial, module))
                    {
                        Log.Instance.log($"Error adding CPFlight module: {module.Name} / {module.Serial}. Likely Joystick Serial conflict.", LogSeverity.Error);
                        module.Shutdown();
                        continue;
                    }

                    module.OnButtonPressed += Js_OnButtonPressed;
                    module.OnDisconnected += Js_OnDisconnected;
                    module.Connect(Handle);
                    added++;
                    Log.Instance.log($"Adding CPFlight controller: {module.Name}", LogSeverity.Info);
                }
                catch (Exception ex)
                {
                    Log.Instance.log($"Error adding CPFlight module {module.Name}: {ex.Message}", LogSeverity.Error);
                    module.Shutdown();
                }
            }

            return added;
        }

        /// <summary>Takes back a controller whose set-up failed half way, so it does not stay in the list without working.</summary>
        private void RemoveFailedCpFlightController(CpFlightController joystick, bool isRegistered)
        {
            if (joystick is null) return;

            try
            {
                if (isRegistered) Joysticks.TryRemove(joystick.Serial, out _);
                joystick.OnButtonPressed -= Js_OnButtonPressed;
                joystick.OnDisconnected -= Js_OnDisconnected;
                if (joystick is CpFlightMcp737 panel) panel.ModulesConnected -= CpFlightPanel_ModulesConnected;
                joystick.Shutdown();
            }
            catch (Exception ex)
            {
                Log.Instance.log($"Error removing the failed CPFlight controller {joystick.Name}: {ex.Message}", LogSeverity.Warn);
            }
        }

        private void Js_OnDisconnected(object sender, EventArgs e)
        {
            var js = sender as Joystick;
            Log.Instance.log($"Joystick disconnected: {js.Name}.", LogSeverity.Info);
            Joysticks.TryRemove(js.Serial, out _);
        }

        private bool HasAxisOrButtons(Joystick js)
        {
            return
                js.Capabilities.AxeCount > 0 ||
                js.Capabilities.ButtonCount > 0;
        }

        private void Js_OnButtonPressed(object sender, InputEventArgs e)
        {
            foreach (var classified in VirtualButtonEvents.Observe(e))
            {
                OnButtonPressed?.Invoke(sender, classified);
            }
        }

        /// <summary>See SyntheticButtonEventGenerator.ResolveTimings.</summary>
        public void SetButtonTimingsResolver(Func<InputEventArgs, List<ButtonTimings>> resolver)
        {
            VirtualButtonEvents.ResolveTimings = resolver;
        }

        public virtual Joystick GetJoystickBySerial(string serial)
        {
            return Joysticks.Values.ToList().Find(js => js.Serial == serial);
        }

        public Dictionary<String, int> GetStatistics()
        {
            var result = new Dictionary<string, int>
            {
                ["Joysticks.Count"] = Joysticks.Count()
            };

            foreach (var joystick in Joysticks.Values)
            {
                var key = $"Joysticks.Model.{joystick.Name}";

                if (!result.ContainsKey(key))
                {
                    result[key] = 0;
                }

                result[key] += 1;
            }

            return result;
        }
    }
}