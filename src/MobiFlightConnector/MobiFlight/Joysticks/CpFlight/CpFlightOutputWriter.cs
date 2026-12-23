using MobiFlightCpFlight.Protocol;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// Keeps what the config wants on the panel (button LEDs and display windows), remembers what was already sent, and
    /// sends the difference through a <see cref="CpFlightConnection"/> when the panel is ready. It also lets a knob own
    /// its display window after a turn (see <see cref="NoteKnobTurn"/>), and sends a changed LED a second time to catch
    /// a command the panel missed. Everything model specific (which command a LED needs, which outputs clear at stop) comes
    /// from the <see cref="CpFlightDeviceDescription"/>.
    /// <para>
    /// Not thread safe. The adapter calls every member with its own lock held.
    /// </para>
    /// </summary>
    internal sealed class CpFlightOutputWriter
    {
        private const string BatteryOutputId = "BATTERY";

        // The panel starts lit after K999, so "lit" needs no command.
        private const int BatteryLit = 1;

        // The speed window (V02). It shows IAS or Mach, depending on the IAS/MACH MODE output.
        private const int SpeedDisplayIndex = 2;

        // After a knob turn the config gets this long to catch up (knob -> input config -> variable -> display config)
        // before the value it holds is written to the window again.
        private static readonly TimeSpan KnobHold = TimeSpan.FromMilliseconds(500);

        // The panel can miss a LED command when several arrive together, and the adapter would never know. A short
        // while after the last LED change the LEDs that were changed are sent once more, which is harmless when
        // the panel did get them and puts right the ones it missed.
        private static readonly TimeSpan LedVerifyDelay = TimeSpan.FromMilliseconds(300);

        private readonly string name;
        private readonly string connectionText;
        private readonly CpFlightDeviceDescription device;
        private readonly CpFlightConnection connection;
        private readonly Func<DateTime> now;

        // What the config wants and what the panel was last sent, per LED (by output id) and per display window (by display index).
        private readonly Dictionary<string, int> desiredLeds = new();
        private readonly Dictionary<string, int> sentLeds = new();
        private readonly Dictionary<int, string> desiredDisplays = new();
        private readonly Dictionary<int, string> sentDisplays = new();

        // Until when a display window is left alone after its knob was turned.
        private readonly Dictionary<int, DateTime> knobHold = new();

        // The windows a knob owns: a window is in here from the knob turn until the config wants a different value
        // than it wanted at the turn. The value is the command the config wanted at the turn, or null when it
        // wanted none. While the config still wants that same command, nothing is written to the window.
        private readonly Dictionary<int, string> knobOwnedWindows = new();

        // The number the config asked for, and the number the panel reported from its own knob, per window.
        // When they are equal the window already shows it: writing it back would only let the firmware change it
        // (it truncates altitude and V/S to hundreds, so a knob value of 250 would come back as 200).
        private readonly Dictionary<int, double> desiredRaw = new();
        private readonly Dictionary<int, double> knobValue = new();

        private readonly HashSet<string> ledsToVerify = [];
        private DateTime ledVerifyAt = DateTime.MaxValue;

        /// <param name="name">The controller name, used to prefix every log line.</param>
        /// <param name="connectionText">The port or address of the panel, shown in log lines.</param>
        /// <param name="device">The outputs and displays of the panel's model.</param>
        /// <param name="connection">The link the commands are sent through.</param>
        /// <param name="now">The clock, replaced by a fake one in tests.</param>
        public CpFlightOutputWriter(string name, string connectionText, CpFlightDeviceDescription device,
            CpFlightConnection connection, Func<DateTime> now)
        {
            ArgumentNullException.ThrowIfNull(device);
            ArgumentNullException.ThrowIfNull(connection);

            this.name = name;
            this.connectionText = connectionText;
            this.device = device;
            this.connection = connection;
            this.now = now;
        }

        /// <summary>
        /// True while something the config wants has not been sent yet. The adapter mirrors it into the base class flag
        /// that says the outputs need an update.
        /// </summary>
        public bool RequiresUpdate { get; private set; }

        /// <summary>
        /// The session was (re)started, so the panel has forgotten everything it was sent. Everything the config wants is
        /// sent again once the panel is ready. The battery is the exception: the panel starts lit after K999, so
        /// "lit" needs no command.
        /// </summary>
        public void Restart()
        {
            sentLeds.Clear();
            sentDisplays.Clear();
            knobOwnedWindows.Clear();
            sentLeds[BatteryOutputId] = BatteryLit;
        }

        /// <summary>Remembers the state the config wants for a LED. It is sent on the next <see cref="Flush"/>.</summary>
        /// <param name="id">The output id from the device description.</param>
        /// <param name="state">The normalised state, as given by <see cref="CpFlightOutputInfo.NormalizeState"/>.</param>
        public void SetLed(string id, int state)
        {
            if (desiredLeds.TryGetValue(id, out int current) && current == state) return;

            desiredLeds[id] = state;
            RequiresUpdate = true;
        }

        /// <summary>
        /// Remembers the command the config wants for a display window. It is sent on the next <see cref="Flush"/>
        /// unless the window already shows the value.
        /// </summary>
        /// <param name="displayIndex">The display window (V01, V02, and so on).</param>
        /// <param name="command">The ready-to-send command for the value.</param>
        /// <param name="rawValue">The number the config asked for, or null when the text is not a plain number.</param>
        /// <param name="value">The text the config gave, only used for the log.</param>
        public void SetDisplay(int displayIndex, string command, double? rawValue, string value)
        {
            if (rawValue is not null) desiredRaw[displayIndex] = rawValue.Value;

            if (desiredDisplays.TryGetValue(displayIndex, out string current) && current == command) return;

            desiredDisplays[displayIndex] = command;
            Log.Instance.log($"{name} ({connectionText}) config wants {command} (value '{value}')", LogSeverity.Debug);
            RequiresUpdate = true;
        }

        /// <summary>
        /// A knob was turned, so the window shows the knob's value and not the one written last. The knob now owns the
        /// window: it keeps the knob's value until the config wants a different value than the one it wanted at the
        /// turn. That covers a config that has no way to follow the knob (no simulator connected, or a value the
        /// simulator ignores), whose old value must not be written back over the turn. A config that loops the knob
        /// value through a variable changes its wanted value, so it takes the window back and, when it echoes the knob,
        /// nothing is written. Writes are also held back for a moment, because that loop has not caught up yet.
        /// <para>
        /// Accepted trade-off: when the simulator ignores a knob change, the window keeps the knob's value and does
        /// not snap back to the simulator's.
        /// </para>
        /// </summary>
        public void NoteKnobTurn(int displayIndex, double value)
        {
            sentDisplays.Remove(displayIndex);
            knobHold[displayIndex] = now() + KnobHold;
            knobValue[displayIndex] = value;
            knobOwnedWindows[displayIndex] = desiredDisplays.GetValueOrDefault(displayIndex);
        }

        /// <summary>
        /// Prepares the panel for the end of a config run. Forgets every wanted, sent and knob-reported display value, and
        /// any knob hold: without a running config nothing keeps them current, and writing the old value back after a
        /// knob turn would undo the turn. The next config run then writes its first value to each window even if it
        /// equals the value the previous run wrote. Every LED that clears at stop is switched off, and the off command is
        /// always sent, even if the LED is believed to be off already: the panel can miss a command sent in a burst, and
        /// this is the last chance to clear a LED that stayed lit. Call <see cref="Flush"/> afterwards.
        /// </summary>
        public void PrepareStop()
        {
            desiredDisplays.Clear();
            desiredRaw.Clear();
            sentDisplays.Clear();
            knobValue.Clear();
            knobHold.Clear();
            knobOwnedWindows.Clear();

            foreach (var output in device.Outputs)
            {
                if (!output.ClearAtStop) continue;
                SetLed(output.Id, 0);
                sentLeds.Remove(output.Id);
            }
        }

        /// <summary>
        /// Sends what changed since the last flush. Before the panel is ready the values are only kept: the panel drops
        /// commands sent during startup, so everything is sent when the session becomes ready.
        /// </summary>
        public void Flush()
        {
            if (!connection.IsReady) return;

            // Battery first, so the other outputs land in the intended panel state.
            if (!FlushLed(BatteryOutputId)) return;

            foreach (var id in desiredLeds.Keys.Where(k => k != BatteryOutputId).ToList())
            {
                if (!FlushLed(id)) return;
            }

            foreach (var (index, command) in desiredDisplays.ToList())
            {
                if (sentDisplays.TryGetValue(index, out string sent) && sent == command) continue;
                if (knobHold.TryGetValue(index, out DateTime until) && now() < until) continue;

                if (knobOwnedWindows.TryGetValue(index, out string commandAtTurn))
                {
                    // The config still wants what it wanted when the knob was turned: the knob keeps the window.
                    if (command == commandAtTurn) continue;

                    // The config wants something new, so it takes the window back.
                    knobOwnedWindows.Remove(index);
                }

                if (knobValue.TryGetValue(index, out double shown)
                    && desiredRaw.TryGetValue(index, out double wanted)
                    && Math.Abs(shown - wanted) < 0.0001)
                {
                    // The knob already put this value on the window.
                    sentDisplays[index] = command;
                    continue;
                }

                if (!connection.Send(command)) return;
                knobValue.Remove(index);
                Log.Instance.log($"{name} ({connectionText}) sent {command}", LogSeverity.Debug);
                sentDisplays[index] = command;
            }

            VerifyLeds();
            RequiresUpdate = false;
        }

        private void VerifyLeds()
        {
            if (ledsToVerify.Count == 0 || now() < ledVerifyAt) return;

            var ids = ledsToVerify.ToList();
            ledsToVerify.Clear();
            ledVerifyAt = DateTime.MaxValue;

            foreach (var id in ids)
            {
                if (!desiredLeds.TryGetValue(id, out int desired)) continue;

                var command = device.FindOutput(id)?.ToCommand(desired);
                if (command is null || !connection.Send(command)) return;
                Log.Instance.log($"{name} ({connectionText}) sent {command} (check)", LogSeverity.Debug);
            }
        }

        private bool FlushLed(string id)
        {
            if (!desiredLeds.TryGetValue(id, out int desired)) return true;
            if (sentLeds.TryGetValue(id, out int sent) && sent == desired) return true;

            var command = device.FindOutput(id)?.ToCommand(desired);
            if (command is not null && !connection.Send(command)) return false;
            if (command is not null) Log.Instance.log($"{name} ({connectionText}) sent {command}", LogSeverity.Debug);

            sentLeds[id] = desired;

            if (device.FindOutput(id)?.Kind == CpFlightOutputKind.MachMode)
            {
                // The panel keeps one value for IAS and another for Mach, and switching mode shows the stored value of
                // the new mode (".40" if none was ever written). Forget what was sent to the speed window so the wanted
                // value is written straight after this command, in the same update.
                sentDisplays.Remove(SpeedDisplayIndex);
                knobValue.Remove(SpeedDisplayIndex);
                knobOwnedWindows.Remove(SpeedDisplayIndex);
            }

            // Outputs whose description turns VerifyAfterSend off (lamp test, backlight) are left out:
            // sending them again would restart the test.
            if (device.FindOutput(id)?.VerifyAfterSend == true)
            {
                ledsToVerify.Add(id);
                ledVerifyAt = now() + LedVerifyDelay;
            }

            return true;
        }
    }
}
