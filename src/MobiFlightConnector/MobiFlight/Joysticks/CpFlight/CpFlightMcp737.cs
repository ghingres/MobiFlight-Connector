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
    /// This class enumerates the devices of the joystick definition, takes the lock all three parts rely on, and raises
    /// the events outside that lock. The panel never lights a button LED itself: the config does.
    /// </summary>
    internal class CpFlightMcp737 : Joystick
    {
        /// <summary>Every MobiFlight joystick definition made for a CPFlight panel starts with this ("CPFlight MCP737PRO").</summary>
        public const string DefinitionPrefix = CpFlightJoystickInfo.InstanceNamePrefix;

        /// <summary>The name of the joystick definition for a model, for example "CPFlight MCP737NG" for "MCP737NG".</summary>
        public static string DefinitionNameFor(string model) => CpFlightJoystickInfo.InstanceNameFor(model);

        /// <summary>True when the definition belongs to a CPFlight panel, so it is never matched against a DirectInput or HID device.</summary>
        public static bool IsCpFlightDefinition(string instanceName)
            => instanceName is not null && instanceName.StartsWith(DefinitionPrefix, StringComparison.Ordinal);

        private readonly CpFlightEndpoint endpoint;
        private readonly Func<DateTime> now;

        // When the switch positions are sent to the simulator again, or null when they are not. Only touched with the gate held.
        private DateTime? switchResendAt;
        // The keys, LED outputs and displays of this panel, read from the device file of its model (for example device.mcp737el.json).
        private readonly CpFlightDeviceDescription device;

        // The three parts this adapter is built from. The adapter itself is only the MobiFlight side: it enumerates the
        // devices of the joystick definition, raises the events and takes the lock; the parts do the panel work.
        private readonly CpFlightConnection connection;
        private readonly CpFlightInputMapper inputs;
        private readonly CpFlightOutputWriter outputs;

        private readonly Lock gate = new();
        private readonly HashSet<string> warned = new();
        private bool shutdown;

        public override string Name => Definition?.InstanceName ?? DefinitionNameFor(endpoint?.Model);

        public override string Serial => this.endpoint.ControllerSerial;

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
                    if (!CpFlightDisplayTest.TryGetCommand(device, outputId, value, out int displayIndex, out string command))
                        return CpFlightTestOutputResult.NotAllowed;

                    // The previous window's test is over: its AfterTest outputs are set, then this window's BeforeTest
                    // outputs (once per window, not once per value), then the value.
                    var display = device.FindDisplayById(outputId);
                    ClearOtherTestWindows(display.DisplayId);
                    var setFirst = PrepareTestWindow(display, includeStartValue: false);

                    outputs.SetTestDisplay(displayIndex, command);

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

            if (includeStartValue && CpFlightDisplayTest.TryGetStartCommand(device, display.DisplayId, out int displayIndex, out string command))
            {
                outputs.SetTestDisplay(displayIndex, command);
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
        public CpFlightMcp737(JoystickDefinition definition, CpFlightEndpoint endpoint, CpFlightOffsetStore offsetStore = null)
            : this(definition, endpoint, CreateTransport(definition, endpoint), () => DateTime.UtcNow, offsetStore: offsetStore)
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
            CpFlightDeviceDescription device = null, CpFlightOffsetStore offsetStore = null)
            : base(null, definition)
        {
            ArgumentNullException.ThrowIfNull(endpoint);
            this.endpoint = endpoint;
            this.now = now;
            this.device = device ?? CpFlightDeviceCatalog.Find(endpoint.Model)
                ?? throw new InvalidOperationException(
                    $"No device description for {endpoint.Model} was found. " +
                    $"Expected a {CpFlightDeviceDescriptionLoader.FilePattern} file below the '{CpFlightDeviceCatalog.DefaultFolder}' folder. " +
                    string.Join(" ", CpFlightDeviceCatalog.Problems));

            connection = new CpFlightConnection(Name, endpoint, this.device, transport, now);
            outputs = new CpFlightOutputWriter(Name, endpoint.ConnectionText, this.device, connection, now);
            inputs = new CpFlightInputMapper(Name, this.device, outputs, ButtonEvent, AxisEvent);

            connection.Started += (sender, e) => outputs.Restart();
            connection.Ready += (sender, e) => FlushOutputs();
            connection.KeyReceived += inputs.OnKeyReceived;
            connection.ValueReceived += inputs.OnValueReceived;
            connection.StateDump += inputs.OnStateDump;

            if (offsetStore is not null) ShareOffsetValues(offsetStore);
        }

        // The offsets of this model's values are declared in the shared store, and every offset message the panel sends
        // is written to it. The store reports a problem (an undeclared offset, a wrong size) once through its own callback.
        private void ShareOffsetValues(CpFlightOffsetStore offsetStore)
        {
            offsetStore.DeclareValuesOf(device);
            connection.OffsetValueReceived += (sender, e) => offsetStore.Write(e.Offset, e.Size, e.Value);
        }

        public override void Connect(IntPtr handle)
        {
            lock (gate)
            {
                if (Buttons.Count == 0)
                {
                    EnumerateDevices();
                    EnumerateOutputDevices();
                }

                connection.Start();
            }
        }

        public override void Update()
        {
            List<Action> toRaise;
            lock (gate)
            {
                if (shutdown) return;

                // A momentary press is released one update later.
                toRaise = inputs.TakeReleases();

                connection.EnsureStarted();
                connection.Poll();
                FlushOutputs();
                ResendSwitchesWhenDue();

                inputs.TakeEventsInto(toRaise);
            }

            // Raised outside the lock: handlers may call back into SetOutputDeviceState. Each one is guarded on its own,
            // so a handler that throws cannot swallow the events queued behind it (a lost release leaves a button pressed).
            foreach (var raise in toRaise)
            {
                try
                {
                    raise();
                }
                catch (Exception ex)
                {
                    Log.Instance.log($"{Name}: a handler of a panel input threw {ex.GetType().Name}: {ex.Message}", LogSeverity.Error);
                }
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

        protected override void EnumerateDevices()
        {
            Buttons.Clear();
            Axes.Clear();
            inputs.ResetMapping();

            Definition?.Inputs?.ForEach(input =>
            {
                if (input.Type == JoystickDeviceType.Button)
                {
                    Buttons.Add(new JoystickDevice { Name = input.Name, Label = input.Label, Type = DeviceType.Button, JoystickDeviceType = JoystickDeviceType.Button });
                    inputs.MapButton(input.Id, Buttons.Count - 1);
                }
                else if (input.Type == JoystickDeviceType.Axis)
                {
                    Axes.Add(new JoystickDevice { Name = input.Name, Label = input.Label, Type = DeviceType.AnalogInput, JoystickDeviceType = JoystickDeviceType.Axis });

                    // The device file says which V message belongs to the axis: the AxisId of a display window, or of an
                    // entry in InputAxes for a value without a window (the bank angle selector, V09).
                    var displayIndex = device.FindDisplayIndexByAxisId(input.Id);
                    if (displayIndex is null)
                    {
                        // Only a joystick file someone wrote by hand can name such an axis. It stays in the list, so a
                        // config that uses it still shows it, but the panel never reports a value for it.
                        Log.Instance.log($"{Name}: axis {input.Id} ('{input.Label}') of the joystick definition is not an AxisId in the device file of {device.Model}, so it never reports a value.", LogSeverity.Warn);
                        return;
                    }

                    inputs.MapAxis(displayIndex.Value, Axes.Count - 1);
                }
            });
        }

        // Raises the current switch positions again, as the base class does for DirectInput devices.
        public override void Retrigger()
        {
            lock (gate)
            {
                inputs.QueueSwitchPresses();
            }
        }

        /// <summary>
        /// The simulator connected or loaded an aircraft while a config runs: the position of every switch, ON and OFF, is
        /// sent again once the aircraft had time to load (<c>SwitchResendMs</c> in the device file). Without this the
        /// simulator never learns the positions, because they were sent when the config started, before it was there.
        /// Another call before that moment starts the wait again. Safe to call from any thread.
        /// </summary>
        internal void ScheduleSwitchResend()
        {
            lock (gate)
            {
                if (shutdown) return;

                switchResendAt = now() + this.device.Timing.SwitchResend;
            }
        }

        /// <summary>Drops a resend that is still waiting, because the config stopped. Safe to call from any thread.</summary>
        internal void CancelSwitchResend()
        {
            lock (gate)
            {
                switchResendAt = null;
            }
        }

        /// <summary>True while the switch positions wait to be sent again.</summary>
        internal bool IsSwitchResendPending
        {
            get
            {
                lock (gate)
                {
                    return switchResendAt is not null;
                }
            }
        }

        // Queues the switch positions when their moment has come. Call with the gate held.
        private void ResendSwitchesWhenDue()
        {
            if (switchResendAt is null || now() < switchResendAt) return;

            switchResendAt = null;
            var queued = inputs.QueueSwitchPositions();
            Log.Instance.log($"{Name}: sending {queued} switch positions again, because the simulator loaded an aircraft.", LogSeverity.Info);
        }

        private Action ButtonEvent(int index, MobiFlightButton.InputEvent inputEvent)
        {
            var device = Buttons[index];
            return () => TriggerButtonPressed(this, new InputEventArgs
            {
                Controller = new Controller { Name = Name, Serial = Serial },
                Device = new DeviceReference { Type = device.Type, Name = device.Name, Label = device.Label },
                InputType = DeviceType.Button,
                Value = (int)inputEvent
            });
        }

        private Action AxisEvent(int index, double value)
        {
            var device = Axes[index];
            return () => TriggerButtonPressed(this, new InputEventArgs
            {
                Controller = new Controller { Name = Name, Serial = Serial },
                Device = new DeviceReference { Type = device.Type, Name = device.Name, Label = device.Label },
                InputType = DeviceType.AnalogInput,
                Value = value
            });
        }

        protected override void EnumerateOutputDevices()
        {
            Lights.Clear();

            Definition?.Outputs?.ForEach(device =>
            {
                if (device.Type == DeviceType.LcdDisplay.ToString())
                {
                    Lights.Add(new JoystickOutputDisplay
                    {
                        Name = device.Id,
                        Label = device.Label,
                        Type = DeviceType.LcdDisplay,
                        Cols = device.Cols,
                        Lines = device.Lines,
                        Byte = device.Byte
                    });
                }
                else
                {
                    Lights.Add(new JoystickOutputDevice
                    {
                        Name = device.Id,
                        Label = device.Label,
                        Byte = device.Byte,
                        Bit = device.Bit
                    });
                }
            });
        }

        public override IEnumerable<DeviceType> GetConnectedOutputDeviceTypes()
        {
            return [DeviceType.Output, DeviceType.LcdDisplay];
        }

        protected override void OnSetOutputDeviceState(string name, byte state)
        {
            lock (gate)
            {
                var light = Lights.FirstOrDefault(l => l.Type != DeviceType.LcdDisplay && (l.Label == name || l.Name == name));
                var output = light is null ? null : this.device.FindOutput(light.Name);
                if (output is null)
                {
                    Log.Instance.log($"{Name}: unknown output '{name}'.", LogSeverity.Debug);
                    return;
                }

                light.State = state;
                outputs.SetLed(output.Id, output.NormalizeState(state));
                RequiresOutputUpdate = outputs.RequiresUpdate;
            }
        }

        protected override void OnSetLcdDisplay(string address, string value)
        {
            lock (gate)
            {
                var display = this.device.FindDisplayById(address);
                if (display is null)
                {
                    if (warned.Add("address " + address))
                        Log.Instance.log($"{Name} received a display value for unknown address '{address}'.", LogSeverity.Warn);
                    return;
                }

                // A blank value means "clear this window", for example the end of test mode. The panel has no
                // generic blank command, so leave the window showing what it shows and do not treat it as bad input.
                if (string.IsNullOrWhiteSpace(value))
                {
                    Log.Instance.log($"{Name} ({this.endpoint.ConnectionText}) ignored a blank value for '{address}'.", LogSeverity.Debug);
                    return;
                }

                if (!CpFlightMcp737DisplayFormatter.TryFormat(display, value, out string command))
                {
                    if (warned.Add("value " + address))
                        Log.Instance.log($"{Name} received non-numeric value '{value}' for '{address}', ignoring.", LogSeverity.Warn);
                    return;
                }

                if (Lights.Find(l => l.Name == address) is JoystickOutputDisplay lcd) lcd.Text = value;

                double? raw = CpFlightMcp737DisplayFormatter.TryParseNumber(value, out double number) ? number : null;
                outputs.SetDisplay(display.DisplayIndex, command, raw, value);
                RequiresOutputUpdate = outputs.RequiresUpdate;
            }
        }

        public override void UpdateOutputDeviceStates()
        {
            lock (gate)
            {
                FlushOutputs();
            }
        }

        // Turns the button LEDs off when the config stops. The battery state stays as the config left it.
        // The display windows are left showing what they show, but the writer forgets the values the config wanted
        // (see CpFlightOutputWriter.PrepareStop).
        protected override void OnStop()
        {
            lock (gate)
            {
                outputs.PrepareStop();

                foreach (var light in Lights)
                {
                    light.State = 0;
                }

                FlushOutputs();
            }
        }

        // Sends what changed since the last flush, and keeps the base class flag in step with the writer.
        private void FlushOutputs()
        {
            outputs.Flush();
            RequiresOutputUpdate = outputs.RequiresUpdate;
        }
    }
}
