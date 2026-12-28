using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>How a state number from the config becomes an L command. Plain LEDs use <see cref="Led"/>; the rest are special cases.</summary>
    public enum CpFlightOutputKind
    {
        /// <summary>State 0 = off (action 11), anything else = on (action 01).</summary>
        Led,
        /// <summary>LED 55: state 0 = IAS (L1155), anything else = Mach (L1055).</summary>
        MachMode,
        /// <summary>LED 96: state 0 = no letter (L1196), 1 = flashing A (L0196), 2 or more = flashing B (L2196).</summary>
        SpeedLetter,
        /// <summary>LED 97: state 1 sends the software A/T disengage (L0097); state 0 sends nothing.</summary>
        AutoThrottleDisengage,
        /// <summary>LED 95: state 0 = cold and dark (L1195), anything else = lit (L0195). Needs the panel setting bAt = On.</summary>
        Battery,
        /// <summary>
        /// X command: state 0 blanks a window (X1002, X1005), anything else shows it again (X1102, X1105).
        /// The window keeps its value and its knob while blank. The V/S window is also controlled by LED 31; the last command wins.
        /// </summary>
        DisplayWindow
    }

    /// <summary>One LED or function the host sets with an <c>L</c> command, as described in the device file.</summary>
    public sealed class CpFlightOutputInfo
    {
        /// <summary>Unique id of the output, also its id in the joystick definition.</summary>
        public string Id { get; }

        /// <summary>The two digits at the end of the L command (for example 27 in L0127), or of the X command for a display window (02 in X1102).</summary>
        public int Component { get; }

        public CpFlightOutputKind Kind { get; }

        /// <summary>The label of the output in the joystick definition. The id, unless the device file gives another one.</summary>
        public string JoystickLabel { get; }

        /// <summary>
        /// The byte of the output in the joystick definition. The component number, unless the device file gives another
        /// one (a window output such as X1002 has the same number as display V02, and a byte is used once).
        /// </summary>
        public int JoystickByte { get; }

        /// <summary>Optional longer explanation, shown in the generated documentation.</summary>
        public string Description { get; }

        /// <summary>
        /// True when the command is sent a second time shortly after, to cover a command the panel missed.
        /// Defaults to true for plain LEDs. Lamp test and backlight turn this off, because repeating them would
        /// restart the test.
        /// </summary>
        public bool VerifyAfterSend { get; }

        /// <summary>
        /// True when the adapter turns the output off when the config stops. Defaults to true except for the
        /// battery and the auto-throttle disengage, which keep whatever state the config left.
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

        public CpFlightOutputInfo(string id, int component, CpFlightOutputKind kind,
            bool? verifyAfterSend = null, bool? clearAtStop = null, string description = "",
            string joystickLabel = null, int? joystickByte = null, string rewritesDisplay = null,
            int? stateAfterStart = null, bool sendFirst = false)
        {
            Id = id;
            Component = component;
            Kind = kind;
            JoystickLabel = joystickLabel ?? id;
            JoystickByte = joystickByte ?? component;
            Description = description ?? string.Empty;
            RewritesDisplay = rewritesDisplay;
            StateAfterStart = stateAfterStart;
            SendFirst = sendFirst;
            VerifyAfterSend = verifyAfterSend ?? kind == CpFlightOutputKind.Led;
            ClearAtStop = clearAtStop ?? !(kind == CpFlightOutputKind.Battery
                || kind == CpFlightOutputKind.AutoThrottleDisengage
                || kind == CpFlightOutputKind.DisplayWindow);
        }

        /// <summary>The panel command for a new state, or null when the state needs no command.</summary>
        public string ToCommand(int state)
        {
            switch (Kind)
            {
                case CpFlightOutputKind.Led:
                    return CpFlightMcp737Protocol.Led(state == 0 ? CpFlightLedAction.Off : CpFlightLedAction.On, Component);
                case CpFlightOutputKind.MachMode:
                    return CpFlightMcp737Protocol.Led(state == 0 ? CpFlightLedAction.Off : CpFlightLedAction.AlternateOn, Component);
                case CpFlightOutputKind.SpeedLetter:
                    if (state == 0) return CpFlightMcp737Protocol.Led(CpFlightLedAction.Off, Component);
                    return CpFlightMcp737Protocol.Led(state == 1 ? CpFlightLedAction.On : CpFlightLedAction.Special, Component);
                case CpFlightOutputKind.AutoThrottleDisengage:
                    return state == 0 ? null : CpFlightMcp737Protocol.Led(CpFlightLedAction.Disengage, Component);
                case CpFlightOutputKind.Battery:
                    return CpFlightMcp737Protocol.Led(state == 0 ? CpFlightLedAction.Off : CpFlightLedAction.On, Component);
                case CpFlightOutputKind.DisplayWindow:
                    return CpFlightMcp737Protocol.Window(state != 0, Component);
                default:
                    return null;
            }
        }

        /// <summary>Folds a raw state to the values the output distinguishes, so equal commands are not sent twice.</summary>
        public int NormalizeState(int state)
        {
            switch (Kind)
            {
                case CpFlightOutputKind.SpeedLetter:
                    return state <= 0 ? 0 : (state == 1 ? 1 : 2);
                default:
                    return state <= 0 ? 0 : 1;
            }
        }
    }
}
