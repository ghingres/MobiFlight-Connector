using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// Turns what the panel reports (keys, switch positions, knob values) into the button and axis events MobiFlight
    /// expects. Buttons are momentary (press, then release on the next update) or switches (press = ON,
    /// release = OFF); the knobs are analog inputs that carry the display value. The events are collected here and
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

        // Events are collected while the adapter's lock is held and raised after it is released.
        private readonly List<Action> events = [];
        private List<Action> releases = [];

        // Which button of the adapter belongs to a button number of the device file, and which axis to an encoder command.
        private readonly Dictionary<int, int> buttonIndexByNumber = new();
        private readonly Dictionary<string, int> axisIndexByCommand = new();

        // The last known position of each switch, by its button number.
        private readonly Dictionary<int, bool> switchState = new();

        private readonly HashSet<string> warned = [];

        /// <param name="name">The controller name, used to prefix every log line.</param>
        /// <param name="device">The keys, switch groups and displays of the panel's model.</param>
        /// <param name="outputs">Told about knob turns, because a turned knob changes what the window shows.</param>
        /// <param name="buttonEvent">Builds the event for a button index and a press or release.</param>
        /// <param name="axisEvent">Builds the event for an axis index and a value.</param>
        public CpFlightInputMapper(string name, CpFlightDeviceDescription device, CpFlightOutputWriter outputs,
            Func<int, MobiFlightButton.InputEvent, Action> buttonEvent, Func<int, double, Action> axisEvent)
        {
            ArgumentNullException.ThrowIfNull(device);
            ArgumentNullException.ThrowIfNull(outputs);
            ArgumentNullException.ThrowIfNull(buttonEvent);
            ArgumentNullException.ThrowIfNull(axisEvent);

            this.name = name;
            this.device = device;
            this.outputs = outputs;
            this.buttonEvent = buttonEvent;
            this.axisEvent = axisEvent;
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
        /// Hands out the releases that were queued by the previous update, so a momentary press is released one update
        /// later. Call it before polling the panel.
        /// </summary>
        public List<Action> TakeReleases()
        {
            var due = releases;
            releases = [];
            return due;
        }

        /// <summary>Adds the events collected since the last call to <paramref name="target"/> and forgets them. Call it after polling the panel.</summary>
        public void TakeEventsInto(List<Action> target)
        {
            ArgumentNullException.ThrowIfNull(target);

            target.AddRange(events);
            events.Clear();
        }

        /// <summary>
        /// Queues a press for every switch that is currently ON, as the base class does for DirectInput devices. Knob values are
        /// not queued: a knob here is an absolute display value that the sim owns, and replaying the value the panel
        /// happened to hold would drive the sim to it when MobiFlight starts.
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
        }

        /// <summary>
        /// Queues the current position of every known switch: a press for ON, a release for OFF. Used once the simulator has
        /// loaded an aircraft, whose switches may stand differently from the panel's. Knob values are not queued, for the
        /// reason given at <see cref="QueueSwitchPresses"/>.
        /// </summary>
        /// <returns>The number of switches queued.</returns>
        public int QueueSwitchPositions()
        {
            var queued = 0;
            foreach (var (buttonNumber, on) in switchState)
            {
                if (!buttonIndexByNumber.TryGetValue(buttonNumber, out int index)) continue;

                events.Add(buttonEvent(index, on ? MobiFlightButton.InputEvent.PRESS : MobiFlightButton.InputEvent.RELEASE));
                queued++;
            }

            return queued;
        }

        /// <summary>A key was reported: a momentary button is pressed now and released on the next update, a switch position is applied.</summary>
        public void OnKeyReceived(object sender, CpFlightKeyEventArgs e)
        {
            var group = device.FindSwitchGroup(e.Command);
            if (group is not null)
            {
                ApplySwitch(group, e.Command == group.OnCommand);
                return;
            }

            if (device.FindKey(e.Command)?.Button is int buttonNumber && buttonIndexByNumber.TryGetValue(buttonNumber, out int index))
            {
                events.Add(buttonEvent(index, MobiFlightButton.InputEvent.PRESS));
                releases.Add(buttonEvent(index, MobiFlightButton.InputEvent.RELEASE));
                return;
            }

            Log.Instance.log($"{name}: ignoring unknown key {e.Command}.", LogSeverity.Debug);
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
            // A value for a window this panel does not have (for example a chained EFIS reporting V10 to V13) is none
            // of this controller's business: it must not leave state behind that the display writer would act on.
            var hasAxis = axisIndexByCommand.TryGetValue(e.Command, out int index);
            if (!hasAxis && device.FindDisplay(e.Command) is null) return;

            outputs.NoteKnobTurn(e.Command, e.Value);

            if (!hasAxis) return;

            events.Add(axisEvent(index, e.Value));
        }

        // The first position seen only raises a press when it is ON; after that, every change raises an event.
        private void ApplySwitch(CpFlightSwitchGroup group, bool on)
        {
            var known = switchState.TryGetValue(group.Button, out bool previous);
            switchState[group.Button] = on;

            if (!buttonIndexByNumber.TryGetValue(group.Button, out int index)) return;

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
