using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// One LED or function the host sets, as described in the device file. The file lists the complete command of every
    /// state, so this class does not know what the output is: a LED, a letter in a window or a window that is blanked
    /// are all the same to it.
    /// </summary>
    public sealed class CpFlightOutputInfo
    {
        /// <summary>The state that stands for off, blank or normal.</summary>
        public const int OffState = 0;

        /// <summary>The state that stands for on or shown. An output can have higher states too.</summary>
        public const int OnState = 1;

        private readonly int highestState;

        /// <summary>Unique id of the output, also its id in the joystick definition.</summary>
        public string Id { get; }

        /// <summary>The label of the output in the joystick definition. The id, unless the device file gives another one.</summary>
        public string Label { get; }

        /// <summary>The command the panel gets for each state, for example 0 = L1121 and 1 = L0121. A state that is not listed sends nothing.</summary>
        public IReadOnlyDictionary<int, string> States { get; }

        /// <summary>Optional longer explanation, shown in the generated documentation.</summary>
        public string Description { get; }

        /// <summary>
        /// True (the default) when the command is sent a second time shortly after, to cover a command the panel missed.
        /// Lamp test and backlight turn this off, because repeating them would restart the test.
        /// </summary>
        public bool VerifyAfterSend { get; }

        /// <summary>
        /// True (the default) when the adapter turns the output off when the config stops. The battery, the auto-throttle
        /// disengage and the window outputs turn this off, so they keep whatever state the config left.
        /// </summary>
        public bool ClearAtStop { get; }

        /// <summary>
        /// The id of the display whose wanted value is written again after every change of this output, or null for none.
        /// The IAS/MACH MODE output names the speed window: the panel keeps one value per mode and shows the stored one
        /// after a change.
        /// </summary>
        public string RewritesDisplay { get; }

        /// <summary>
        /// The state the panel itself has right after a session starts, or null when it is not known. The first command
        /// is only sent when the config wants another state. The battery has 1: the panel starts lit after K999.
        /// </summary>
        public int? StateAfterStart { get; }

        /// <summary>
        /// True when this output is sent before all others, because it decides the state of the panel the others land
        /// in (the battery: cold and dark, or lit).
        /// </summary>
        public bool SendFirst { get; }

        /// <summary>
        /// True when the output is the power of the panel (the battery). The panel reports every switch position again after
        /// the "on" command, and the session has to know that command to expect them.
        /// </summary>
        public bool PanelPower { get; }

        /// <param name="states">The complete command for each state; at least one.</param>
        /// <param name="label">The label in the joystick definition; null means the id.</param>
        public CpFlightOutputInfo(string id, IReadOnlyDictionary<int, string> states, bool verifyAfterSend = true, bool clearAtStop = true,
            string description = "", string label = null, string rewritesDisplay = null, int? stateAfterStart = null,
            bool sendFirst = false, bool panelPower = false)
        {
            ArgumentNullException.ThrowIfNull(states);
            if (states.Count == 0) throw new ArgumentException("An output needs at least one state.", nameof(states));

            Id = id;
            Label = label ?? id;
            States = states;
            highestState = states.Keys.Max();
            Description = description ?? string.Empty;
            VerifyAfterSend = verifyAfterSend;
            ClearAtStop = clearAtStop;
            RewritesDisplay = rewritesDisplay;
            StateAfterStart = stateAfterStart;
            SendFirst = sendFirst;
            PanelPower = panelPower;
        }

        /// <summary>The panel command for a state, or null when the file lists none for it, so nothing is sent.</summary>
        public string ToCommand(int state) => States.GetValueOrDefault(NormalizeState(state));

        /// <summary>
        /// Folds a raw state to the range of the file, so equal commands are not sent twice: a negative state counts as 0, a
        /// state above the highest one listed as the highest.
        /// </summary>
        public int NormalizeState(int state) => Math.Clamp(state, OffState, Math.Max(OffState, highestState));
    }
}
