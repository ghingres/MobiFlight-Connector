using MobiFlight.Base;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// CPFlight MCP737 mode control panel (EL, NG or PRO) on a serial (USB) port. The model comes from the endpoint
    /// and selects the device description file. The panel is not a game controller: this class owns a
    /// <see cref="CpFlightSession"/> and turns its messages into the controller events MobiFlight expects.
    /// Buttons are momentary (press, then release on the next update) or switches (press = ON, release = OFF);
    /// the six knobs are analog inputs that carry the display value. LED and display values are kept and
    /// replayed once the panel is ready. The panel never lights a button LED itself: the config does.
    /// </summary>
    internal class CpFlightMcp737el : Joystick
    {
        /// <summary>The name of the MobiFlight joystick definition of the MCP737EL.</summary>
        public const string DefinitionName = "CPFlight MCP737EL";

        /// <summary>Every MobiFlight joystick definition made for a CPFlight panel starts with this ("CPFlight MCP737PRO").</summary>
        public const string DefinitionPrefix = "CPFlight ";

        /// <summary>The name of the joystick definition for a model, for example "CPFlight MCP737NG" for "MCP737NG".</summary>
        public static string DefinitionNameFor(string model) => DefinitionPrefix + model;

        /// <summary>True when the definition belongs to a CPFlight panel, so it is never matched against a DirectInput or HID device.</summary>
        public static bool IsCpFlightDefinition(string instanceName)
            => instanceName != null && instanceName.StartsWith(DefinitionPrefix, StringComparison.Ordinal);

        private const string BatteryOutputId = "BATTERY";
        // The panel starts lit after K999, so "lit" needs no command.
        private const int BatteryLit = 1;
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);
        // After a knob turn the config gets this long to catch up (knob -> input config -> variable -> display config)
        // before the value it holds is written to the window again.
        private static readonly TimeSpan KnobHold = TimeSpan.FromMilliseconds(500);

        private readonly CpFlightEndpoint _endpoint;
        // The keys, LED outputs and displays of this panel, read from the device file of its model (for example mcp737el.cpflight.json).
        private readonly CpFlightDeviceDescription _device;
        private readonly CpFlightSession _session;
        private readonly Func<DateTime> _now;
        private readonly Lock _gate = new();

        // Events are collected while the lock is held and raised after it is released.
        private readonly List<Action> _events = [];
        private List<Action> _releases = [];

        private readonly Dictionary<int, int> _buttonIndexByKey = new();
        private readonly Dictionary<int, int> _switchButtonIndex = new();
        private readonly Dictionary<int, int> _axisIndexByDisplay = new();
        private readonly Dictionary<int, bool> _switchState = new();
        private readonly Dictionary<int, double> _lastValues = new();

        // The speed window (V02). It shows IAS or Mach, depending on the IAS/MACH MODE output.
        private const int SpeedDisplayIndex = 2;

        // The bank angle limit selector. The panel reports it as V09 (10, 15, 20, 25 or 30). MobiFlight only accepts axis
        // ids 48 to 55, so it is exposed as axis 54 (Slider1); the six knob windows use axis ids 48 to 53 (display + 47).
        private const int BankAngleAxisId = 54;
        private const int BankAngleDisplayIndex = 9;

        private readonly Dictionary<string, int> _desiredLeds = new();
        private readonly Dictionary<string, int> _sentLeds = new();
        private readonly Dictionary<int, string> _desiredDisplays = new();
        private readonly Dictionary<int, string> _sentDisplays = new();
        private readonly Dictionary<int, DateTime> _knobHold = new();
        // The number the config asked for, and the number the panel reported from its own knob, per window.
        // When they are equal the window already shows it: writing it back would only let the firmware change it
        // (it truncates altitude and V/S to hundreds, so a knob value of 250 would come back as 200).
        private readonly Dictionary<int, double> _desiredRaw = new();
        private readonly Dictionary<int, double> _knobValue = new();
        private readonly HashSet<string> _warned = new();

        // The panel can miss a LED command when several arrive together, and the adapter would never know. A short
        // while after the last LED change the LEDs that were changed are sent once more, which is harmless when
        // the panel did get them and puts right the ones it missed.
        private static readonly TimeSpan LedVerifyDelay = TimeSpan.FromMilliseconds(300);
        private readonly HashSet<string> _ledsToVerify = new();
        private DateTime _ledVerifyAt = DateTime.MaxValue;

        private readonly ICpFlightTransport _transport;

        // A TCP/IP connection is made in the background, so a slow or unreachable panel never blocks the polling thread.
        // Null while no connection attempt is running.
        private Task _pendingOpen;

        private DateTime _nextAttempt = DateTime.MinValue;
        private string _lastFailure = string.Empty;
        private bool _shutdown;

        public override string Name => Definition?.InstanceName ?? DefinitionName;

        public override string Serial => _endpoint.ControllerSerial;

        public CpFlightMcp737el(JoystickDefinition definition, CpFlightEndpoint endpoint)
            : this(definition, endpoint, CreateTransport(definition, endpoint), () => DateTime.UtcNow)
        {
        }

        /// <summary>The serial port or the TCP/IP connection the endpoint describes.</summary>
        private static ICpFlightTransport CreateTransport(JoystickDefinition definition, CpFlightEndpoint endpoint)
        {
            ArgumentNullException.ThrowIfNull(endpoint);

            if (endpoint.Type == CpFlightEndpointType.Serial)
                return new SerialCpFlightTransport(endpoint.Port);

            return new TcpCpFlightTransport(
                endpoint.Host,
                endpoint.TcpPort,
                TimeSpan.FromSeconds(endpoint.ConnectTimeoutSeconds),
                text => Log.Instance.log($"{definition?.InstanceName ?? DefinitionName} ({endpoint.ConnectionText}): {text}", LogSeverity.Info));
        }

        // Testing seam: tests supply a fake port and clock, and may supply the device description.
        // Without one, the description is looked up in the catalog of device files on disk.
        internal CpFlightMcp737el(JoystickDefinition definition, CpFlightEndpoint endpoint, ICpFlightTransport transport, Func<DateTime> now,
            CpFlightDeviceDescription device = null)
            : base(null, definition)
        {
            ArgumentNullException.ThrowIfNull(endpoint);
            _endpoint = endpoint;
            _transport = transport;
            _now = now;
            _device = device ?? CpFlightDeviceCatalog.Find(endpoint.Model)
                ?? throw new InvalidOperationException(
                    $"No device description for {endpoint.Model} was found. " +
                    $"Expected a {CpFlightDeviceDescriptionLoader.FilePattern} file below the '{CpFlightDeviceCatalog.DefaultFolder}' folder. " +
                    string.Join(" ", CpFlightDeviceCatalog.Problems));
            _session = new CpFlightSession(transport, now, device: _device);
            _session.Ready += OnSessionReady;
            _session.Failed += OnSessionFailed;
            _session.KeyReceived += OnKeyReceived;
            _session.ValueReceived += OnValueReceived;
            _session.StateDump += OnStateDump;
            _session.Diagnostic += (s, text) => Log.Instance.log($"{Name} ({_endpoint.ConnectionText}): {text}", LogSeverity.Info);
            _session.MessageReceived += (s, text) => Log.Instance.log($"{Name} ({_endpoint.ConnectionText}) received {text}", LogSeverity.Debug);
        }

        #region Connection

        public override void Connect(IntPtr handle)
        {
            lock (_gate)
            {
                if (Buttons.Count == 0)
                {
                    EnumerateDevices();
                    EnumerateOutputDevices();
                }

                StartSession();
            }
        }

        public override void Update()
        {
            List<Action> toRaise;
            lock (_gate)
            {
                if (_shutdown) return;

                // A momentary press is released one update later.
                toRaise = _releases;
                _releases = [];

                EnsureSession();
                if (_session.State is CpFlightSessionState.Starting or CpFlightSessionState.Ready)
                {
                    _session.Poll();
                }
                FlushOutputs();

                toRaise.AddRange(_events);
                _events.Clear();
            }

            // Raised outside the lock: handlers may call back into SetOutputDeviceState.
            foreach (var raise in toRaise)
            {
                raise();
            }
        }

        public override void Shutdown()
        {
            lock (_gate)
            {
                _shutdown = true;
                _session.Dispose();
            }

            base.Shutdown();
        }

        private void EnsureSession()
        {
            if (_session.State is CpFlightSessionState.Starting or CpFlightSessionState.Ready) return;
            if (_now() < _nextAttempt) return;

            StartSession();
        }

        private void StartSession()
        {
            if (_session.State is CpFlightSessionState.Starting or CpFlightSessionState.Ready) return;

            // A TCP/IP connection takes seconds when the panel is off or the address is wrong. Open it in the background and
            // start the session on a later poll, when the connection is ready.
            if (_transport is ICpFlightAsyncOpen asyncOpen && !TryFinishBackgroundOpen(asyncOpen)) return;

            try
            {
                _session.Start();
                _sentLeds.Clear();
                _sentDisplays.Clear();
                _sentLeds[BatteryOutputId] = BatteryLit;
                Log.Instance.log($"{Name}: connecting to {_endpoint.ConnectionText}.", LogSeverity.Debug);
            }
            catch (UnauthorizedAccessException)
            {
                LogFailure($"Cannot open {_endpoint.ConnectionText}: another program is using the port (for example CPFlight's FS_COM).");
                _nextAttempt = _now() + RetryDelay;
            }
            catch (Exception ex)
            {
                LogFailure($"Cannot open {_endpoint.ConnectionText}: {ex.Message}");
                _nextAttempt = _now() + RetryDelay;
            }
        }

        /// <summary>
        /// Drives the background connection of a TCP/IP transport. Returns true when the connection is ready and the
        /// session can start; false while it is still connecting or after it failed (the retry is then scheduled).
        /// </summary>
        private bool TryFinishBackgroundOpen(ICpFlightAsyncOpen asyncOpen)
        {
            if (_pendingOpen == null)
            {
                Log.Instance.log($"{Name}: connecting to {_endpoint.ConnectionText} (timeout {_endpoint.ConnectTimeoutSeconds} s).", LogSeverity.Debug);
                _pendingOpen = asyncOpen.OpenAsync();
                return false;
            }

            if (!_pendingOpen.IsCompleted) return false;

            var finished = _pendingOpen;
            _pendingOpen = null;

            if (finished.IsFaulted)
            {
                var error = finished.Exception?.GetBaseException();
                var stage = error is CpFlightConnectException connectError ? $"{connectError.Stage} stage: " : string.Empty;
                LogFailure($"Cannot connect to {_endpoint.ConnectionText} ({stage}{error?.Message}).");
                _nextAttempt = _now() + RetryDelay;
                return false;
            }

            return true;
        }

        private void OnSessionReady(object sender, EventArgs e)
        {
            _lastFailure = string.Empty;
            var info = _session.Info;
            Log.Instance.log($"{Name} ready on {_endpoint.ConnectionText} (model {info.Model}, firmware {info.Firmware}).", LogSeverity.Info);
            WarnWhenModelDiffers(info.Model);
            if (!string.IsNullOrEmpty(info.Modules))
            {
                Log.Instance.log($"{Name} reports connected modules: {info.Modules}. They are not supported yet.", LogSeverity.Info);
            }

            FlushOutputs();
        }

        // The user picks the model in the CPFlight panels dialog, but the panel itself says what it is. The controller (its
        // name, serial and inputs) was created from the model the user picked and cannot change while MobiFlight runs, so a
        // difference is reported once and the panel keeps working with the picked model. The commands of the MCP737 models
        // are the same; the device files differ in their descriptions.
        private void WarnWhenModelDiffers(string reportedModel)
        {
            if (string.IsNullOrEmpty(reportedModel) || reportedModel == _device.Model) return;
            if (!_warned.Add("model " + reportedModel)) return;

            var knownText = CpFlightDeviceCatalog.Find(reportedModel) != null
                ? $"Select {reportedModel} in the CPFlight panels dialog to match it."
                : $"There is no device description for {reportedModel}; please report this model name so it can be added.";
            Log.Instance.log(
                $"{Name} ({_endpoint.ConnectionText}): the panel reports model {reportedModel}, but it is set up as {_device.Model}. " +
                $"It keeps working as {_device.Model}. {knownText}",
                LogSeverity.Warn);
        }

        private void OnSessionFailed(object sender, EventArgs e)
        {
            LogFailure($"{_endpoint.ConnectionText}: {_session.FailureReason}");
            _nextAttempt = _now() + RetryDelay;
        }

        // The same failure repeats every few seconds while the panel is unplugged: log it once.
        private void LogFailure(string text)
        {
            if (text == _lastFailure) return;

            _lastFailure = text;
            Log.Instance.log($"{Name}: {text} Will retry.", LogSeverity.Warn);
        }

        #endregion

        #region Inputs

        protected override void EnumerateDevices()
        {
            Buttons.Clear();
            Axes.Clear();
            _buttonIndexByKey.Clear();
            _switchButtonIndex.Clear();
            _axisIndexByDisplay.Clear();

            Definition?.Inputs?.ForEach(input =>
            {
                if (input.Type == JoystickDeviceType.Button)
                {
                    Buttons.Add(new JoystickDevice { Name = input.Name, Label = input.Label, Type = DeviceType.Button, JoystickDeviceType = JoystickDeviceType.Button });
                    var index = Buttons.Count - 1;
                    if (_device.SwitchGroups.Contains(input.Id)) _switchButtonIndex[input.Id] = index;
                    else _buttonIndexByKey[input.Id] = index;
                }
                else if (input.Type == JoystickDeviceType.Axis)
                {
                    // Axis ids 48 to 53 are the usages X to RotationZ, in the order of the displays V01 to V06.
                    // Axis id 54 is the bank angle selector: the panel reports it as V09 (10, 15, 20, 25 or 30) while
                    // HDG SEL is held, and has no display window of its own that the host can write.
                    Axes.Add(new JoystickDevice { Name = input.Name, Label = input.Label, Type = DeviceType.AnalogInput, JoystickDeviceType = JoystickDeviceType.Axis });
                    var displayIndex = input.Id == BankAngleAxisId ? BankAngleDisplayIndex : input.Id - 47;
                    _axisIndexByDisplay[displayIndex] = Axes.Count - 1;
                }
            });
        }

        private void OnKeyReceived(object sender, CpFlightKeyEventArgs e)
        {
            if (_buttonIndexByKey.TryGetValue(e.KeyId, out int index))
            {
                _events.Add(ButtonEvent(index, MobiFlightButton.InputEvent.PRESS));
                _releases.Add(ButtonEvent(index, MobiFlightButton.InputEvent.RELEASE));
                return;
            }

            var group = _device.GetSwitchGroup(e.KeyId);
            if (group >= 0)
            {
                ApplySwitch(group, _device.IsSwitchOn(e.KeyId));
                return;
            }

            Log.Instance.log($"{Name}: ignoring unknown key K{e.KeyId:D3}.", LogSeverity.Debug);
        }

        // The first position seen only raises a press when it is ON; after that, every change raises an event.
        private void ApplySwitch(int group, bool on)
        {
            var known = _switchState.TryGetValue(group, out bool previous);
            _switchState[group] = on;

            if (!_switchButtonIndex.TryGetValue(group, out int index)) return;

            if (!known)
            {
                if (on) _events.Add(ButtonEvent(index, MobiFlightButton.InputEvent.PRESS));
                return;
            }

            if (previous == on) return;

            _events.Add(ButtonEvent(index, on ? MobiFlightButton.InputEvent.PRESS : MobiFlightButton.InputEvent.RELEASE));
        }

        private void OnStateDump(object sender, CpFlightStateDumpEventArgs e)
        {
            foreach (var group in _device.SwitchGroups)
            {
                if (e.SwitchKeys.Contains(group)) ApplySwitch(group, true);
                else if (e.SwitchKeys.Contains(group + 1)) ApplySwitch(group, false);
            }

            Log.Instance.log($"{Name}: {e.Kind} state dump with {e.SwitchKeys.Count} switch positions.", LogSeverity.Debug);

            if (e.Kind == CpFlightDumpKind.Restore && e.SwitchKeys.Count == 0 && _warned.Add("battery"))
            {
                Log.Instance.log($"{Name}: the panel did not answer the battery command. Cold and dark only works when the panel's own 'bAt' setting is On.", LogSeverity.Warn);
            }
        }

        private void OnValueReceived(object sender, CpFlightValueEventArgs e)
        {
            // A knob turn changes the window, so the value we wrote last is no longer on the display. Forget that it
            // was sent and hold back writes to this window for a moment: a config that loops the knob value through
            // a variable has not caught up yet, and its old value would otherwise overwrite the knob.
            _sentDisplays.Remove(e.DisplayIndex);
            _knobHold[e.DisplayIndex] = _now() + KnobHold;
            _knobValue[e.DisplayIndex] = e.Value;

            if (!_axisIndexByDisplay.TryGetValue(e.DisplayIndex, out int index)) return;

            _lastValues[e.DisplayIndex] = e.Value;
            _events.Add(AxisEvent(index, e.Value));
        }

        // Raises the current switch positions again, as the base class does for DirectInput devices. Knob values are
        // not raised: a knob here is an absolute display value that the sim owns, and replaying the value the panel
        // happened to hold would drive the sim to it when MobiFlight starts.
        public override void Retrigger()
        {
            lock (_gate)
            {
                foreach (var (group, on) in _switchState)
                {
                    if (on && _switchButtonIndex.TryGetValue(group, out int index))
                    {
                        _events.Add(ButtonEvent(index, MobiFlightButton.InputEvent.PRESS));
                    }
                }
            }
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

        #endregion

        #region Outputs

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
            lock (_gate)
            {
                var light = Lights.FirstOrDefault(l => l.Type != DeviceType.LcdDisplay && (l.Label == name || l.Name == name));
                var output = light == null ? null : _device.FindOutput(light.Name);
                if (output == null)
                {
                    Log.Instance.log($"{Name}: unknown output '{name}'.", LogSeverity.Debug);
                    return;
                }

                light.State = state;
                SetDesiredLed(output.Id, output.NormalizeState(state));
            }
        }

        protected override void OnSetLcdDisplay(string address, string value)
        {
            lock (_gate)
            {
                var display = _device.FindDisplayById(address);
                if (display == null)
                {
                    if (_warned.Add("address " + address))
                        Log.Instance.log($"{Name} received a display value for unknown address '{address}'.", LogSeverity.Warn);
                    return;
                }

                // A blank value means "clear this window", for example the end of test mode. The panel has no
                // generic blank command, so leave the window showing what it shows and do not treat it as bad input.
                if (string.IsNullOrWhiteSpace(value))
                {
                    Log.Instance.log($"{Name} ({_endpoint.ConnectionText}) ignored a blank value for '{address}'.", LogSeverity.Debug);
                    return;
                }

                if (!Mcp737elDisplayFormatter.TryFormat(display.DisplayIndex, value, out string command))
                {
                    if (_warned.Add("value " + address))
                        Log.Instance.log($"{Name} received non-numeric value '{value}' for '{address}', ignoring.", LogSeverity.Warn);
                    return;
                }

                if (Lights.Find(l => l.Name == address) is JoystickOutputDisplay lcd) lcd.Text = value;

                if (Mcp737elDisplayFormatter.TryParseNumber(value, out double raw)) _desiredRaw[display.DisplayIndex] = raw;

                if (_desiredDisplays.TryGetValue(display.DisplayIndex, out string current) && current == command) return;

                _desiredDisplays[display.DisplayIndex] = command;
                Log.Instance.log($"{Name} ({_endpoint.ConnectionText}) config wants {command} (value '{value}')", LogSeverity.Debug);
                RequiresOutputUpdate = true;
            }
        }

        public override void UpdateOutputDeviceStates()
        {
            lock (_gate)
            {
                FlushOutputs();
            }
        }

        // Turns the button LEDs off when the config stops. The battery state stays as the config left it.
        // The display windows are left showing what they show, but the adapter forgets the values the config wanted:
        // without a running config nothing keeps them current, and writing the old value back after a knob turn
        // would undo the turn.
        protected override void OnStop()
        {
            lock (_gate)
            {
                ForgetDisplayValues();

                foreach (var output in _device.Outputs)
                {
                    if (!output.ClearAtStop) continue;
                    SetDesiredLed(output.Id, 0);

                    // Always send the off command, even if it believes the LED is already off: the panel can miss a
                    // command sent in a burst, and this is the last chance to clear a LED that stayed lit.
                    _sentLeds.Remove(output.Id);
                }

                foreach (var light in Lights)
                {
                    light.State = 0;
                }

                FlushOutputs();
            }
        }

        // Forgets every wanted, sent and knob-reported display value, and any knob hold. The next config run then
        // writes its first value to each window even if it equals the value the previous run wrote.
        private void ForgetDisplayValues()
        {
            _desiredDisplays.Clear();
            _desiredRaw.Clear();
            _sentDisplays.Clear();
            _knobValue.Clear();
            _knobHold.Clear();
        }

        private void SetDesiredLed(string id, int state)
        {
            if (_desiredLeds.TryGetValue(id, out int current) && current == state) return;

            _desiredLeds[id] = state;
            RequiresOutputUpdate = true;
        }

        // Sends what changed since the last flush. Before the panel is ready the values are only kept: the panel drops
        // commands sent during startup, so everything is sent when the session becomes ready.
        private void FlushOutputs()
        {
            if (_session.State != CpFlightSessionState.Ready) return;

            // Battery first, so the other outputs land in the intended panel state.
            if (!FlushLed(BatteryOutputId)) return;

            foreach (var id in _desiredLeds.Keys.Where(k => k != BatteryOutputId).ToList())
            {
                if (!FlushLed(id)) return;
            }

            foreach (var (index, command) in _desiredDisplays.ToList())
            {
                if (_sentDisplays.TryGetValue(index, out string sent) && sent == command) continue;
                if (_knobHold.TryGetValue(index, out DateTime until) && _now() < until) continue;

                if (_knobValue.TryGetValue(index, out double shown)
                    && _desiredRaw.TryGetValue(index, out double wanted)
                    && Math.Abs(shown - wanted) < 0.0001)
                {
                    // The knob already put this value on the window.
                    _sentDisplays[index] = command;
                    continue;
                }

                if (!_session.Send(command)) return;
                _knobValue.Remove(index);
                Log.Instance.log($"{Name} ({_endpoint.ConnectionText}) sent {command}", LogSeverity.Debug);
                _sentDisplays[index] = command;
            }

            VerifyLeds();
            RequiresOutputUpdate = false;
        }

        private void VerifyLeds()
        {
            if (_ledsToVerify.Count == 0 || _now() < _ledVerifyAt) return;

            var ids = _ledsToVerify.ToList();
            _ledsToVerify.Clear();
            _ledVerifyAt = DateTime.MaxValue;

            foreach (var id in ids)
            {
                if (!_desiredLeds.TryGetValue(id, out int desired)) continue;

                var command = _device.FindOutput(id)?.ToCommand(desired);
                if (command == null || !_session.Send(command)) return;
                Log.Instance.log($"{Name} ({_endpoint.ConnectionText}) sent {command} (check)", LogSeverity.Debug);
            }
        }

        private bool FlushLed(string id)
        {
            if (!_desiredLeds.TryGetValue(id, out int desired)) return true;
            if (_sentLeds.TryGetValue(id, out int sent) && sent == desired) return true;

            var command = _device.FindOutput(id)?.ToCommand(desired);
            if (command != null && !_session.Send(command)) return false;
            if (command != null) Log.Instance.log($"{Name} ({_endpoint.ConnectionText}) sent {command}", LogSeverity.Debug);

            _sentLeds[id] = desired;

            if (_device.FindOutput(id)?.Kind == CpFlightOutputKind.MachMode)
            {
                // The panel keeps one value for IAS and another for Mach, and switching mode shows the stored value of
                // the new mode (".40" if none was ever written). Forget what was sent to the speed window so the wanted
                // value is written straight after this command, in the same update.
                _sentDisplays.Remove(SpeedDisplayIndex);
                _knobValue.Remove(SpeedDisplayIndex);
            }

            // Outputs whose description turns VerifyAfterSend off (lamp test, backlight) are left out:
            // sending them again would restart the test.
            if (_device.FindOutput(id)?.VerifyAfterSend == true)
            {
                _ledsToVerify.Add(id);
                _ledVerifyAt = _now() + LedVerifyDelay;
            }

            return true;
        }

        #endregion
    }
}
