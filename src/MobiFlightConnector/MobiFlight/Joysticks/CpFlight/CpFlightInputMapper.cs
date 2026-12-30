using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// Turns what the panel reports (keys, switch positions, knob values) into the button and axis events MobiFlight
    /// expects. Buttons are momentary (press, then release on the next update), switches (press = ON, release = OFF) or
    /// positions of a selector (press when the selector enters it, release when it leaves it); the knobs are analog inputs that carry the display value.
    /// A relative knob does not know the value: its analog input carries the step, and it presses a button for the direction. The events are collected here and
    /// raised by the adapter outside its lock, which is why they are handed out as plain actions.
    /// <para>
    /// The mapper does not know the joystick lists of the adapter. The adapter tells it, while it enumerates its
    /// devices, which button or axis index belongs to which button number or encoder command, and gives it two factories that build
    /// the event for an index.
    /// </para>
    /// <para>
    /// Not thread safe. The adapter calls every member with its own lock held.
    /// </para>
    /// </summary>
    internal sealed class CpFlightInputMapper
    {
        private readonly string name;
        private readonly CpFlightDeviceDescription device;
        private readonly CpFlightOutputWriter outputs;
        private readonly Func<int, MobiFlightButton.InputEvent, Action> buttonEvent;
        private readonly Func<int, double, Action> axisEvent;
        private readonly Func<DateTime> now;

        // Events are collected while the adapter's lock is held and raised after it is released.
        private readonly List<Action> events = [];

        // The releases of the presses in the event list, and the ones whose press was already handed out. They are kept apart
        // because a module gets its messages while the panel is polled, before its own update: a release that was due at once
        // would overtake its press, and the button would stay pressed.
        private readonly List<(int ButtonIndex, Action Raise)> releases = [];
        private List<Action> dueReleases = [];

        // Which button of the adapter belongs to a button number of the device file, and which axis to an encoder command.
        private readonly Dictionary<int, int> buttonIndexByNumber = new();
        private readonly Dictionary<string, int> axisIndexByCommand = new();

        // The last known position of each switch, and whether each knob that can be switched off is on, by its button number.
        private readonly Dictionary<int, bool> switchState = new();

        // The button of the position each selector stands on, by its group label. A selector is missing until it reported one.
        private readonly Dictionary<string, int> selectorPosition = new();

        // Where each position knob stands, by its command. A knob is missing until it reported.
        private readonly Dictionary<string, double> knobPosition = new();

        // The buttons (by their index) of keys with a ReleaseCommand that are held down now.
        private readonly HashSet<int> heldButtons = [];

        // The parts of a value that came so far, by their index, and until when the others are awaited. Only for a value that
        // comes in several messages.
        private readonly Dictionary<CpFlightValueInfo, (Dictionary<int, long> Parts, DateTime Until)> incompleteValues = [];

        private readonly HashSet<string> warned = [];

        /// <param name="name">The controller name, used to prefix every log line.</param>
        /// <param name="device">The keys, switch groups and displays of the panel's model.</param>
        /// <param name="outputs">Told about knob turns, because a turned knob changes what the window shows.</param>
        /// <param name="buttonEvent">Builds the event for a button index and a press or release.</param>
        /// <param name="axisEvent">Builds the event for an axis index and a value.</param>
        /// <param name="now">The clock, replaced by a fake one in tests.</param>
        public CpFlightInputMapper(string name, CpFlightDeviceDescription device, CpFlightOutputWriter outputs,
            Func<int, MobiFlightButton.InputEvent, Action> buttonEvent, Func<int, double, Action> axisEvent, Func<DateTime> now)
        {
            ArgumentNullException.ThrowIfNull(device);
            ArgumentNullException.ThrowIfNull(outputs);
            ArgumentNullException.ThrowIfNull(buttonEvent);
            ArgumentNullException.ThrowIfNull(axisEvent);
            ArgumentNullException.ThrowIfNull(now);

            this.name = name;
            this.device = device;
            this.outputs = outputs;
            this.buttonEvent = buttonEvent;
            this.axisEvent = axisEvent;
            this.now = now;
        }

        /// <summary>Forgets which button and encoder belongs to which index. Called before the adapter enumerates its devices again.</summary>
        public void ResetMapping()
        {
            buttonIndexByNumber.Clear();
            axisIndexByCommand.Clear();
        }

        /// <summary>Maps an input of the joystick definition to the adapter's button with that index.</summary>
        /// <param name="buttonNumber">The button number of a momentary key or a switch in the device file.</param>
        /// <param name="buttonIndex">The index of the button in the adapter's button list.</param>
        public void MapButton(int buttonNumber, int buttonIndex)
        {
            buttonIndexByNumber[buttonNumber] = buttonIndex;
        }

        /// <summary>Maps an encoder the panel reports values for to the adapter's axis with that index.</summary>
        public void MapAxis(string encoderCommand, int axisIndex)
        {
            axisIndexByCommand[encoderCommand] = axisIndex;
        }

        /// <summary>
        /// Hands out the releases of the presses that the previous update handed out, so a momentary press is released one
        /// update later. Call it before <see cref="TakeEventsInto"/>.
        /// </summary>
        public List<Action> TakeReleases()
        {
            var due = dueReleases;
            dueReleases = [];
            return due;
        }

        /// <summary>Adds the events collected since the last call to <paramref name="target"/> and forgets them. Call it after polling the panel.</summary>
        public void TakeEventsInto(List<Action> target)
        {
            ArgumentNullException.ThrowIfNull(target);

            target.AddRange(events);
            events.Clear();

            dueReleases.AddRange(releases.Select(release => release.Raise));
            releases.Clear();
        }

        /// <summary>
        /// Queues a press for every switch that is currently ON and for the position every selector stands on, as the base class does for
        /// DirectInput devices, and the position of every knob with a fixed range. The value of a knob with a window is not
        /// queued: the sim owns it, and replaying the value the panel happened to hold would drive the sim to it when
        /// MobiFlight starts.
        /// </summary>
        public void QueueSwitchPresses()
        {
            foreach (var (buttonNumber, on) in switchState)
            {
                if (on && buttonIndexByNumber.TryGetValue(buttonNumber, out int index))
                {
                    events.Add(buttonEvent(index, MobiFlightButton.InputEvent.PRESS));
                }
            }

            QueueSelectorPositions();
            QueueKnobPositions();
        }

        // Queues where every position knob stands. Returns the number of knobs queued.
        private int QueueKnobPositions()
        {
            var queued = 0;
            foreach (var (command, position) in knobPosition)
            {
                if (!axisIndexByCommand.TryGetValue(command, out int index)) continue;

                events.Add(axisEvent(index, position));
                queued++;
            }

            return queued;
        }

        // Queues a press for the position every known selector stands on. The other positions were released when the selector
        // left them, so they are not repeated. Returns the number of selectors queued.
        private int QueueSelectorPositions()
        {
            var queued = 0;
            foreach (var buttonNumber in selectorPosition.Values)
            {
                if (!buttonIndexByNumber.TryGetValue(buttonNumber, out int index)) continue;

                events.Add(buttonEvent(index, MobiFlightButton.InputEvent.PRESS));
                queued++;
            }

            return queued;
        }

        /// <summary>
        /// Queues the current position of every known switch (a press for ON, a release for OFF) and selector (a press for the
        /// position it stands on), and of every knob with a fixed range. Used once the simulator has loaded an aircraft, whose
        /// switches may stand differently from the panel's. The values of knobs with a window are not queued, for the reason
        /// given at <see cref="QueueSwitchPresses"/>.
        /// </summary>
        /// <returns>The number of switches, selectors and knobs queued.</returns>
        public int QueueSwitchPositions()
        {
            var queued = 0;
            foreach (var (buttonNumber, on) in switchState)
            {
                if (!buttonIndexByNumber.TryGetValue(buttonNumber, out int index)) continue;

                events.Add(buttonEvent(index, on ? MobiFlightButton.InputEvent.PRESS : MobiFlightButton.InputEvent.RELEASE));
                queued++;
            }

            return queued + QueueSelectorPositions() + QueueKnobPositions();
        }

        /// <summary>A key was reported: a momentary button is pressed now and released on the next update, a switch or selector position is applied.</summary>
        public void OnKeyReceived(object sender, CpFlightKeyEventArgs e)
        {
            var group = device.FindSwitchGroup(e.Command);
            if (group is not null)
            {
                ApplySwitch(group, e.Command == group.OnCommand);
                return;
            }

            var key = device.FindKey(e.Command);
            if (key?.Kind == CpFlightKeyKind.Position)
            {
                ApplySelector(key);
                return;
            }

            if (key?.Button is int buttonNumber && buttonIndexByNumber.TryGetValue(buttonNumber, out int index))
            {
                if (key.ReleaseCommand is null) PressMomentary(index);
                else ApplyHeldButton(index, pressed: e.Command == key.Command);
                return;
            }

            Log.Instance.log($"{name}: ignoring unknown key {e.Command}.", LogSeverity.Debug);
        }

        /// <summary>
        /// The panel sent a finished value, for example a frequency when the button of the radio was pressed. It is raised every
        /// time, also when it equals the one before, because the user pressed the button again.
        /// </summary>
        public void OnOffsetValueReceived(object sender, CpFlightOffsetValueEventArgs e)
        {
            var value = device.FindValueAt(e.Offset, e.Size);
            if (value is null) return;

            if (value.Parts.Count == 1)
            {
                ApplyValue(value, [e.Value]);
                return;
            }

            // An ADF frequency comes in two messages. It is raised once, when both are there.
            var parts = incompleteValues.TryGetValue(value, out var incomplete) ? incomplete.Parts : [];
            var partIndex = value.Parts.ToList().FindIndex(part => part.Offset == e.Offset && part.Size == e.Size);
            parts[partIndex] = e.Value;

            if (parts.Count < value.Parts.Count)
            {
                incompleteValues[value] = (parts, now() + device.Timing.ValueJoin);
                return;
            }

            incompleteValues.Remove(value);
            ApplyValue(value, Enumerable.Range(0, value.Parts.Count).Select(index => parts[index]).ToList());
        }

        /// <summary>
        /// Finishes the values whose missing part did not come in time. The panel sends only what changed, so the missing part is
        /// the one it already stood on. When that is not known, nothing is raised: a wrong frequency would be worse than none.
        /// Called on every update.
        /// </summary>
        public void CompleteLateValues()
        {
            foreach (var (value, (parts, until)) in incompleteValues.ToList())
            {
                if (now() < until) continue;

                incompleteValues.Remove(value);
                if (!outputs.TryGetShown(value.Command, out double shown) || !CpFlightValueFormatter.TryToRawValues(value.Kind, shown, out var shownParts))
                {
                    Log.Instance.log($"{name}: ignoring a part of '{value.Label}', because the other part did not come and the value before it is not known. Set it on the panel once more.", LogSeverity.Warn);
                    continue;
                }

                ApplyValue(value, shownParts.Select((shownPart, index) => parts.TryGetValue(index, out long received) ? received : shownPart).ToList());
            }
        }

        // Raises a complete value and tells the writer that the panel shows it.
        private void ApplyValue(CpFlightValueInfo value, IReadOnlyList<long> rawValues)
        {
            if (!CpFlightValueFormatter.TryDecode(value, rawValues, out double number))
            {
                if (warned.Add("value " + value.Id))
                    Log.Instance.log($"{name}: ignoring {string.Join(" and ", rawValues)} for '{value.Label}', because it is not a {value.Kind}.", LogSeverity.Warn);
                return;
            }

            // The panel already shows it, so the config must not write its old value back over it.
            outputs.NoteKnobTurn(value.Command, number);

            if (axisIndexByCommand.TryGetValue(value.Command, out int index)) events.Add(axisEvent(index, number));
        }

        /// <summary>
        /// Called when the session starts again. Releases every button that is held down, because the message that it was let go
        /// may have been lost with the connection, and forgets the half values.
        /// </summary>
        public void Restart()
        {
            incompleteValues.Clear();
            foreach (var index in heldButtons) events.Add(buttonEvent(index, MobiFlightButton.InputEvent.RELEASE));
            heldButtons.Clear();
        }

        /// <summary>The panel reported every switch position, after start-up or a restore.</summary>
        public void OnStateDump(object sender, CpFlightStateDumpEventArgs e)
        {
            foreach (var group in device.SwitchGroups)
            {
                if (e.SwitchCommands.Contains(group.OnCommand)) ApplySwitch(group, true);
                else if (e.SwitchCommands.Contains(group.OffCommand)) ApplySwitch(group, false);
            }

            Log.Instance.log($"{name}: {e.Kind} state dump with {e.SwitchCommands.Count} switch positions.", LogSeverity.Debug);

            if (e.Kind == CpFlightDumpKind.Restore && e.SwitchCommands.Count == 0 && warned.Add("battery"))
            {
                Log.Instance.log($"{name}: the panel did not answer the battery command. Cold and dark only works when the panel's own 'bAt' setting is On.", LogSeverity.Warn);
            }
        }

        /// <summary>A value was reported, which means a knob was turned.</summary>
        public void OnValueReceived(object sender, CpFlightValueEventArgs e)
        {
            var encoder = device.FindEncoder(e.Command);
            if (encoder?.Kind == CpFlightEncoderKind.Relative)
            {
                ApplyStep(encoder, e.Payload);
                return;
            }

            if (encoder?.Kind == CpFlightEncoderKind.Position)
            {
                ApplyKnobPosition(encoder, e.Value);
                return;
            }

            // A number a radio sent after a text command, for example the HF frequency. Like any other finished value it is
            // raised every time and never repeated when a config starts.
            if (device.FindTextValue(e.Command) is CpFlightValueInfo textValue)
            {
                ApplyValue(textValue, [(long)e.Value]);
                return;
            }

            // A value for a window this panel does not have (for example a chained EFIS reporting V10 to V13) is none
            // of this controller's business: it must not leave state behind that the display writer would act on.
            var hasAxis = axisIndexByCommand.TryGetValue(e.Command, out int index);
            if (!hasAxis && device.FindDisplay(e.Command) is null) return;

            outputs.NoteKnobTurn(e.Command, e.Value);

            if (!hasAxis) return;

            events.Add(axisEvent(index, e.Value));
        }

        // A knob that is switched off sends a number outside its range. That is no position, so it only releases the button of
        // the knob, and the position is not sent again until the knob is on.
        private void ApplyKnobPosition(CpFlightEncoderInfo knob, double position)
        {
            var isOff = knob.OffAbove is int limit && position > limit;
            if (knob.OnButton is int button) ApplySwitch(button, !isOff);

            if (isOff)
            {
                knobPosition.Remove(knob.Command);
                return;
            }

            knobPosition[knob.Command] = position;
            if (axisIndexByCommand.TryGetValue(knob.Command, out int index)) events.Add(axisEvent(index, position));
        }

        // A step is raised every time, also when it equals the one before: each message is one more turn. It is never queued
        // again when a config starts or the simulator loads an aircraft, because that would change the value.
        private void ApplyStep(CpFlightEncoderInfo encoder, string payload)
        {
            if (!CpFlightMcp737Protocol.TryParseRelativeStep(payload, out int step))
            {
                if (warned.Add("step " + encoder.Command))
                    Log.Instance.log($"{name}: ignoring '{payload}' of {encoder.Command} ('{encoder.Label}'), because it is not a direction and a step.", LogSeverity.Warn);
                return;
            }

            // The button goes first, so "Scan for input" finds it: every simulator can use it, and the axis needs an
            // expression that adds the step.
            var buttonNumber = step < 0 ? encoder.DecreaseButton : encoder.IncreaseButton;
            if (buttonNumber is int number && buttonIndexByNumber.TryGetValue(number, out int buttonIndex)) PressMomentary(buttonIndex);

            if (axisIndexByCommand.TryGetValue(encoder.Command, out int axisIndex)) events.Add(axisEvent(axisIndex, step));
        }

        // A button that reports both that it is pressed and that it is let go. A release without a press is no event, and a
        // second press means that the release in between was lost.
        private void ApplyHeldButton(int index, bool pressed)
        {
            if (heldButtons.Remove(index)) events.Add(buttonEvent(index, MobiFlightButton.InputEvent.RELEASE));
            if (!pressed) return;

            heldButtons.Add(index);
            events.Add(buttonEvent(index, MobiFlightButton.InputEvent.PRESS));
        }

        // Presses a button now and releases it on the next update. When it is pressed twice in one update (a knob turned
        // fast), the first press is released before the second, so both count.
        private void PressMomentary(int index)
        {
            foreach (var release in releases.Where(release => release.ButtonIndex == index)) events.Add(release.Raise);
            releases.RemoveAll(release => release.ButtonIndex == index);

            events.Add(buttonEvent(index, MobiFlightButton.InputEvent.PRESS));
            releases.Add((index, buttonEvent(index, MobiFlightButton.InputEvent.RELEASE)));
        }

        // The position the selector leaves is released before the new one is pressed. The panel repeats the position after a
        // new start; that is not a change.
        private void ApplySelector(CpFlightKeyInfo position)
        {
            var known = selectorPosition.TryGetValue(position.GroupLabel, out int previousButton);
            if (known && previousButton == position.Button) return;

            selectorPosition[position.GroupLabel] = position.Button.Value;

            if (known && buttonIndexByNumber.TryGetValue(previousButton, out int previousIndex))
            {
                events.Add(buttonEvent(previousIndex, MobiFlightButton.InputEvent.RELEASE));
            }

            if (buttonIndexByNumber.TryGetValue(position.Button.Value, out int index))
            {
                events.Add(buttonEvent(index, MobiFlightButton.InputEvent.PRESS));
            }
        }

        // The first position seen only raises a press when it is ON; after that, every change raises an event.
        private void ApplySwitch(CpFlightSwitchGroup group, bool on) => ApplySwitch(group.Button, on);

        private void ApplySwitch(int buttonNumber, bool on)
        {
            var known = switchState.TryGetValue(buttonNumber, out bool previous);
            switchState[buttonNumber] = on;

            if (!buttonIndexByNumber.TryGetValue(buttonNumber, out int index)) return;

            if (!known)
            {
                if (on) events.Add(buttonEvent(index, MobiFlightButton.InputEvent.PRESS));
                return;
            }

            if (previous == on) return;

            events.Add(buttonEvent(index, on ? MobiFlightButton.InputEvent.PRESS : MobiFlightButton.InputEvent.RELEASE));
        }
    }
}
