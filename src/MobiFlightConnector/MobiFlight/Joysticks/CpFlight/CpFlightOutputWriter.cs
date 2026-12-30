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
        private readonly string name;
        private readonly string connectionText;
        private readonly CpFlightDeviceDescription device;
        private readonly CpFlightConnection connection;
        private readonly Func<DateTime> now;

        // What the config wants and what the panel was last sent, per LED (by output id) and per display window (by its command, for example V03).
        private readonly Dictionary<string, int> desiredLeds = new();
        private readonly Dictionary<string, int> sentLeds = new();
        private readonly Dictionary<string, string> desiredDisplays = new();
        private readonly Dictionary<string, string> sentDisplays = new();

        // Until when a display window is left alone after its knob was turned.
        private readonly Dictionary<string, DateTime> knobHold = new();

        // The windows a knob owns: a window is in here from the knob turn until the config wants a different value
        // than it wanted at the turn. The value is the command the config wanted at the turn, or null when it
        // wanted none. While the config still wants that same command, nothing is written to the window.
        private readonly Dictionary<string, string> knobOwnedWindows = new();

        // The number the config asked for, and the number the panel reported from its own knob, per window.
        // When they are equal the window already shows it: writing it back would only let the firmware change it
        // (it truncates altitude and V/S to hundreds, so a knob value of 250 would come back as 200).
        private readonly Dictionary<string, double> desiredRaw = new();
        private readonly Dictionary<string, double> knobValue = new();

        // The number each window or value shows, from the config or from the panel itself. Missing while it is not known.
        private readonly Dictionary<string, double> shownNumbers = new();

        // The commands of a wanted value that needs more than one (an ADF frequency), by its first command.
        private readonly Dictionary<string, IReadOnlyList<string>> commandsOfValue = new();

        // A command of the output test or of a capture step (a test value for a window, or an output a window needs), or one
        // command of a value that needs several, that waits its turn. The panel can drop a command sent right after another, so the commands are sent one at a time,
        // Timing.CommandSettle apart, in the order they were queued. Every command is queued twice, so the second copy covers a
        // first one the panel missed (writing the same value again is harmless).
        private sealed class QueuedCommand
        {
            public string Command { get; set; }
            public DateTime Due { get; set; }

            /// <summary>The window the command writes a value to, or null when it sets an output.</summary>
            public string DisplayCommand { get; set; }

            /// <summary>The output the command sets, or null when it writes a window value.</summary>
            public string OutputId { get; set; }

            /// <summary>The state of the output once the command is sent.</summary>
            public int OutputState { get; set; }

            /// <summary>True for a command of the output test or a capture step, false for a value the config wants.</summary>
            public bool IsTest { get; set; } = true;
        }

        private readonly List<QueuedCommand> queuedCommands = new();

        // When the last command went to the panel.
        private DateTime lastSentAt = DateTime.MinValue;

        // The panel can miss a LED command when several arrive together, and the adapter would never know. A short while
        // (Timing.LedVerify) after the last LED change the LEDs that were changed are sent once more, which is harmless
        // when the panel did get them and puts right the ones it missed.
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
        /// sent again once the panel is ready. An output whose state after a start is known (StateAfterStart in the device
        /// file) is the exception: the battery starts lit after K999, so "lit" needs no command.
        /// </summary>
        public void Restart()
        {
            sentLeds.Clear();
            sentDisplays.Clear();
            knobOwnedWindows.Clear();

            // The panel forgot everything and is back on its firmware defaults, so a value remembered from a knob turn
            // no longer says what a window shows. An output test command still waiting is dropped too.
            knobValue.Clear();
            shownNumbers.Clear();
            queuedCommands.Clear();
            foreach (var output in device.Outputs.Where(output => output.StateAfterStart is not null))
            {
                sentLeds[output.Id] = output.NormalizeState(output.StateAfterStart.Value);
            }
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

        // The state the config wanted for each LED the output test touched, from before the first test change (null when
        // the config wanted nothing). EndTest puts these back.
        private readonly Dictionary<string, int?> testRestore = new();

        /// <summary>
        /// Switches a LED for the output test. What the config wanted for that LED is remembered the first time, so
        /// <see cref="EndTest"/> can put it back. Sent on the next <see cref="Flush"/>.
        /// </summary>
        /// <param name="id">The output id from the device description.</param>
        /// <param name="state">The normalised state: 0 off, 1 on.</param>
        public void SetTestLed(string id, int state)
        {
            if (!testRestore.ContainsKey(id))
            {
                testRestore[id] = desiredLeds.TryGetValue(id, out int wanted) ? wanted : null;
            }

            SetLed(id, state);
        }

        /// <summary>
        /// Shows a value in a display window for the output test or a capture step. The command is queued: it goes out
        /// once the panel has settled from the previous command, and a second time shortly after, on the next
        /// <see cref="Flush"/> calls. A value of the same window that has not been sent yet is dropped, so a quick
        /// answer does not wait behind the previous value. The window keeps the value when the test ends: the panel cannot
        /// be asked what a window showed before, so nothing is put back. The owner presses Reset panel (firmware
        /// defaults) or starts a config, which writes every value it wants.
        /// </summary>
        /// <param name="displayCommand">The command of the display window without a value (V01, V02, and so on).</param>
        /// <param name="command">The ready-to-send command for the value.</param>
        public void SetTestDisplay(string displayCommand, string command)
        {
            queuedCommands.RemoveAll(queued => queued.DisplayCommand == displayCommand);
            QueueTwice(new QueuedCommand { Command = command, DisplayCommand = displayCommand });
        }

        /// <summary>
        /// Sets an output a display window needs, or leaves in a given state when the window is done (for example the
        /// V/S window output or the V/S LED). The command is queued like a window value (see <see cref="SetTestDisplay"/>),
        /// so several outputs of one list go out one after the other. It is not kept as something the config wants, so
        /// a later reset does not switch it again, and the output test does not put it back.
        /// </summary>
        /// <param name="output">The output to set.</param>
        /// <param name="state">The state to set: 1 on or shown, 0 off or blank.</param>
        public void QueueTestOutput(CpFlightOutputInfo output, int state)
        {
            int normalizedState = output.NormalizeState(state);
            var command = output.ToCommand(normalizedState);
            if (command is null) return;

            QueueTwice(new QueuedCommand { Command = command, OutputId = output.Id, OutputState = normalizedState });
        }

        // Puts a command in the queue after the ones already there, and a copy of it one settle time after that.
        private void QueueTwice(QueuedCommand first)
        {
            var settledAfterLastSend = lastSentAt + device.Timing.CommandSettle;
            var due = settledAfterLastSend > now() ? settledAfterLastSend : now();
            if (queuedCommands.Count > 0 && queuedCommands[^1].Due + device.Timing.CommandSettle > due)
            {
                due = queuedCommands[^1].Due + device.Timing.CommandSettle;
            }

            first.Due = due;
            queuedCommands.Add(first);
            queuedCommands.Add(new QueuedCommand
            {
                Command = first.Command,
                DisplayCommand = first.DisplayCommand,
                OutputId = first.OutputId,
                OutputState = first.OutputState,
                IsTest = first.IsTest,
                Due = due + device.Timing.CommandSettle,
            });
            RequiresUpdate = true;
        }

        /// <summary>
        /// Ends the output test: every LED it touched goes back to what the config wanted before, or off when the config
        /// wanted nothing. Display windows are left as they are. Does nothing when no test change was made. Call
        /// <see cref="Flush"/> afterwards.
        /// </summary>
        public void EndTest()
        {
            foreach (var (id, previous) in testRestore.ToList())
            {
                SetLed(id, previous ?? 0);
            }

            testRestore.Clear();
        }

        /// <summary>
        /// Remembers the command the config wants for a display window. It is sent on the next <see cref="Flush"/>
        /// unless the window already shows the value.
        /// </summary>
        /// <param name="displayCommand">The command of the display window without a value (V01, V02, and so on).</param>
        /// <param name="command">The ready-to-send command for the value.</param>
        /// <param name="rawValue">The number the config asked for, or null when the text is not a plain number.</param>
        /// <param name="value">The text the config gave, only used for the log.</param>
        public void SetDisplay(string displayCommand, string command, double? rawValue, string value)
        {
            if (rawValue is not null) desiredRaw[displayCommand] = rawValue.Value;

            if (desiredDisplays.TryGetValue(displayCommand, out string current) && current == command) return;

            desiredDisplays[displayCommand] = command;
            Log.Instance.log($"{name} ({connectionText}) config wants {command} (value '{value}')", LogSeverity.Debug);
            RequiresUpdate = true;
        }

        /// <summary>
        /// Remembers the commands the config wants for a value of the device file, such as a radio frequency. It is treated like
        /// a window. When it needs several commands they are queued, because the panel can drop a command that follows
        /// another too closely, and half a frequency would be a wrong one.
        /// </summary>
        /// <param name="valueCommand">The first command of the value, without its number.</param>
        /// <param name="commands">The ready-to-send commands.</param>
        /// <param name="rawValue">The number the panel stands on after the commands.</param>
        /// <param name="value">The text the config gave, only used for the log.</param>
        public void SetValue(string valueCommand, IReadOnlyList<string> commands, double rawValue, string value)
        {
            commandsOfValue[valueCommand] = commands;
            SetDisplay(valueCommand, string.Join(" + ", commands), rawValue, value);
        }

        /// <summary>The number a window or value shows now, as far as it is known.</summary>
        public bool TryGetShown(string displayCommand, out double number) => shownNumbers.TryGetValue(displayCommand, out number);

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
        public void NoteKnobTurn(string displayCommand, double value)
        {
            sentDisplays.Remove(displayCommand);
            shownNumbers[displayCommand] = value;

            // Commands of an older value that still wait would undo what the user just set.
            queuedCommands.RemoveAll(queued => !queued.IsTest && queued.DisplayCommand == displayCommand);

            // The config gets this long to catch up (knob -> input config -> variable -> display config).
            knobHold[displayCommand] = now() + device.Timing.KnobHold;
            knobValue[displayCommand] = value;
            knobOwnedWindows[displayCommand] = desiredDisplays.GetValueOrDefault(displayCommand);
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

            // The SendFirst outputs of the device file (the battery) go first, so the others land in the intended panel state.
            foreach (var output in device.Outputs.Where(output => output.SendFirst))
            {
                if (!FlushLed(output.Id)) return;
            }

            foreach (var id in desiredLeds.Keys.Where(id => device.FindOutput(id)?.SendFirst != true).ToList())
            {
                if (!FlushLed(id)) return;
            }

            if (!SendNextQueuedCommand()) return;

            foreach (var (window, command) in desiredDisplays.ToList())
            {
                if (sentDisplays.TryGetValue(window, out string sent) && sent == command) continue;
                if (knobHold.TryGetValue(window, out DateTime until) && now() < until) continue;

                if (knobOwnedWindows.TryGetValue(window, out string commandAtTurn))
                {
                    // The config still wants what it wanted when the knob was turned: the knob keeps the window.
                    if (command == commandAtTurn) continue;

                    // The config wants something new, so it takes the window back.
                    knobOwnedWindows.Remove(window);
                }

                if (knobValue.TryGetValue(window, out double shown)
                    && desiredRaw.TryGetValue(window, out double wanted)
                    && Math.Abs(shown - wanted) < 0.0001)
                {
                    // The knob already put this value on the window.
                    sentDisplays[window] = command;
                    continue;
                }

                if (commandsOfValue.TryGetValue(window, out var commands) && commands.Count > 1)
                {
                    queuedCommands.RemoveAll(queued => !queued.IsTest && queued.DisplayCommand == window);
                    foreach (var part in commands) QueueTwice(new QueuedCommand { Command = part, DisplayCommand = window, IsTest = false });
                }
                else
                {
                    if (!Send(command)) return;
                    Log.Instance.log($"{name} ({connectionText}) sent {command}", LogSeverity.Debug);
                }

                knobValue.Remove(window);
                if (desiredRaw.TryGetValue(window, out double number)) shownNumbers[window] = number;
                sentDisplays[window] = command;
            }

            VerifyLeds();
            RequiresUpdate = queuedCommands.Count > 0;
        }

        // Sends the oldest queued command when it is due and the panel has settled from the last command, one per
        // flush. False when the panel did not take the command (the flush stops, as for any other command).
        private bool SendNextQueuedCommand()
        {
            if (queuedCommands.Count == 0) return true;

            var next = queuedCommands[0];
            if (now() < next.Due || now() < lastSentAt + device.Timing.CommandSettle) return true;
            if (!Send(next.Command)) return false;

            queuedCommands.RemoveAt(0);
            if (next.OutputId is not null) sentLeds[next.OutputId] = next.OutputState;
            Log.Instance.log($"{name} ({connectionText}) sent {next.Command}{(next.IsTest ? " (output test)" : string.Empty)}", LogSeverity.Debug);
            return true;
        }

        // Every command goes through here so the writer knows when the panel last got one.
        private bool Send(string command)
        {
            if (!connection.Send(command)) return false;

            lastSentAt = now();
            return true;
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
                if (command is null || !Send(command)) return;
                Log.Instance.log($"{name} ({connectionText}) sent {command} (check)", LogSeverity.Debug);
            }
        }

        private bool FlushLed(string id)
        {
            if (!desiredLeds.TryGetValue(id, out int desired)) return true;
            if (sentLeds.TryGetValue(id, out int sent) && sent == desired) return true;

            var command = device.FindOutput(id)?.ToCommand(desired);
            if (command is not null && !Send(command)) return false;
            if (command is not null) Log.Instance.log($"{name} ({connectionText}) sent {command}", LogSeverity.Debug);

            sentLeds[id] = desired;

            var rewrittenDisplay = device.FindDisplayById(device.FindOutput(id)?.RewritesDisplay);
            if (rewrittenDisplay is not null)
            {
                // The device file links the IAS/MACH MODE output to the speed window (RewritesDisplay). The panel keeps one value for IAS and another for Mach, and switching mode shows the stored value of
                // the new mode (".40" if none was ever written). Forget what was sent to the speed window so the wanted
                // value is written straight after this command, in the same update.
                sentDisplays.Remove(rewrittenDisplay.Command);
                knobValue.Remove(rewrittenDisplay.Command);
                knobOwnedWindows.Remove(rewrittenDisplay.Command);
            }

            // Outputs whose description turns VerifyAfterSend off (lamp test, backlight) are left out:
            // sending them again would restart the test.
            if (device.FindOutput(id)?.VerifyAfterSend == true)
            {
                ledsToVerify.Add(id);
                ledVerifyAt = now() + device.Timing.LedVerify;
            }

            return true;
        }
    }
}
