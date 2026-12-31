using MobiFlight.Base;
using MobiFlightCpFlight.Protocol;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// What every CPFlight controller has in common, whether it is the panel on the port (<see cref="CpFlightMcp737"/>) or a
    /// module chained to it (<see cref="CpFlightModuleController"/>): it lists the buttons, axes and outputs of its
    /// joystick definition, raises the input events, and keeps the values the config wants.
    /// <para>
    /// One panel has one connection, and its modules use the same one. They therefore also share one lock, which is
    /// given to the constructor: the connection, the input mappers and the output writers are only touched with it held.
    /// The input events are raised outside that lock.
    /// </para>
    /// </summary>
    internal abstract class CpFlightController : Joystick
    {
        /// <summary>The lock of the panel, shared by all controllers on its connection.</summary>
        protected readonly Lock gate;

        /// <summary>The keys, encoders, outputs and displays of this controller, read from its device file.</summary>
        protected readonly CpFlightDeviceDescription device;

        protected readonly CpFlightInputMapper inputs;
        protected readonly CpFlightOutputWriter outputs;
        protected readonly Func<DateTime> now;

        /// <summary>True once the controller was shut down. Only touched with the gate held.</summary>
        protected bool shutdown;

        private readonly string name;
        private readonly string serial;
        private readonly string connectionText;

        // When the switch positions are sent to the simulator again, or null when they are not. Only touched with the gate held.
        private DateTime? switchResendAt;
        private readonly HashSet<string> warned = [];

        public override string Name => name;

        public override string Serial => serial;

        /// <param name="definition">The joystick definition with the inputs and outputs of this controller.</param>
        /// <param name="name">The controller name shown in MobiFlight.</param>
        /// <param name="serial">The controller serial, by which saved configs find it.</param>
        /// <param name="connectionText">The port or address of the panel, for the log.</param>
        /// <param name="device">The device description of the panel or module.</param>
        /// <param name="connection">The connection of the panel.</param>
        /// <param name="gate">The lock of the panel.</param>
        /// <param name="now">The clock, replaced by a fake one in tests.</param>
        protected CpFlightController(JoystickDefinition definition, string name, string serial, string connectionText,
            CpFlightDeviceDescription device, ICpFlightLink connection, Lock gate, Func<DateTime> now)
            : base(null, definition)
        {
            ArgumentNullException.ThrowIfNull(device);
            ArgumentNullException.ThrowIfNull(connection);
            if (gate is null) throw new ArgumentNullException(nameof(gate)); // ThrowIfNull would convert the Lock to object (CS9216)
            ArgumentNullException.ThrowIfNull(now);

            this.name = name;
            this.serial = serial;
            this.connectionText = connectionText;
            this.device = device;
            this.gate = gate;
            this.now = now;

            outputs = new CpFlightOutputWriter(name, connectionText, device, connection, now);
            inputs = new CpFlightInputMapper(name, device, outputs, ButtonEvent, AxisEvent, now);

            // Both are raised while the panel is polled, so the gate is held.
            connection.Started += (sender, e) =>
            {
                outputs.Restart();
                inputs.Restart();
            };
            connection.Ready += (sender, e) => FlushOutputs();
        }

        /// <summary>Fills the lists of buttons, axes and outputs, unless that was done before. Call with the gate held.</summary>
        protected void EnumerateOnce()
        {
            if (Buttons.Count > 0) return;

            EnumerateDevices();
            EnumerateOutputDevices();
        }

        /// <summary>Talks to the panel before the events of an update are collected. Called with the gate held; only the panel itself does something here.</summary>
        protected virtual void PollPanel()
        {
        }

        public override void Update()
        {
            List<Action> toRaise;
            lock (gate)
            {
                if (shutdown) return;

                // A momentary press is released one update later.
                toRaise = inputs.TakeReleases();

                PollPanel();
                inputs.CompleteLateValues();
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

                    // The device file says which message belongs to the axis: the Command of the encoder with this AxisId,
                    // or of the value with it.
                    var command = device.FindEncoderByAxisId(input.Id)?.Command ?? device.FindValueByAxisId(input.Id)?.Command;
                    if (command is null)
                    {
                        // Only a joystick file someone wrote by hand can name such an axis. It stays in the list, so a
                        // config that uses it still shows it, but the panel never reports a value for it.
                        Log.Instance.log($"{Name}: axis {input.Id} ('{input.Label}') of the joystick definition is not an AxisId in the device file of {device.Model}, so it never reports a value.", LogSeverity.Warn);
                        return;
                    }

                    inputs.MapAxis(command, Axes.Count - 1);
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
            Log.Instance.log($"{Name}: sending {queued} switch and knob positions again, because the simulator loaded an aircraft.", LogSeverity.Info);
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
                var writableValue = this.device.FindValue(address) is { Writable: true } found ? found : null;
                if (display is null && writableValue is null)
                {
                    if (warned.Add("address " + address))
                        Log.Instance.log($"{Name} received a display value for unknown address '{address}'.", LogSeverity.Warn);
                    return;
                }

                // A blank value means "clear this window", for example the end of test mode. The panel has no
                // generic blank command, so leave the window showing what it shows and do not treat it as bad input.
                if (string.IsNullOrWhiteSpace(value))
                {
                    Log.Instance.log($"{Name} ({connectionText}) ignored a blank value for '{address}'.", LogSeverity.Debug);
                    return;
                }

                if (writableValue is not null)
                {
                    WriteValue(writableValue, value);
                    return;
                }

                if (!CpFlightMcp737DisplayFormatter.TryFormat(display, value, out string command))
                {
                    if (warned.Add("value " + address))
                        Log.Instance.log($"{Name} ignores the value '{value}' for '{address}', because the window cannot show it.", LogSeverity.Warn);
                    return;
                }

                if (Lights.Find(l => l.Name == address) is JoystickOutputDisplay lcd) lcd.Text = value;

                double? raw = CpFlightMcp737DisplayFormatter.TryParseNumber(value, out double number) ? number : null;
                outputs.SetDisplay(display.Command, command, raw, value);
                RequiresOutputUpdate = outputs.RequiresUpdate;
            }
        }

        // Sends a value the config wants on the panel, for example a radio frequency. The writer treats it like a window: a value
        // the user set on the panel stays until the config wants another one. Call with the gate held.
        private void WriteValue(CpFlightValueInfo target, string value)
        {
            if (!CpFlightValueFormatter.TryEncode(target, value, out var commands, out double number))
            {
                if (warned.Add("value " + target.Id))
                    Log.Instance.log($"{Name} ignores the value '{value}' for '{target.Id}', because it is not a number from {target.Min} to {target.Max}.", LogSeverity.Warn);
                return;
            }

            if (Lights.Find(light => light.Name == target.Id) is JoystickOutputDisplay lcd) lcd.Text = value;

            outputs.SetValue(target.Command, commands, number, value);
            RequiresOutputUpdate = outputs.RequiresUpdate;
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
        protected virtual void FlushOutputs()
        {
            outputs.Flush();
            RequiresOutputUpdate = outputs.RequiresUpdate;
        }
    }
}
