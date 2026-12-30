using System;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// The <c>Timing</c> block of a device file: how long the program waits around the commands it sends to the panel.
    /// A file without the block, or without one of its fields, gets the default of that field.
    /// </summary>
    public sealed class CpFlightTimingInfo
    {
        /// <summary>The default of <see cref="KnobHold"/> in milliseconds.</summary>
        public const int DefaultKnobHoldMs = 500;

        /// <summary>The default of <see cref="LedVerify"/> in milliseconds.</summary>
        public const int DefaultLedVerifyMs = 300;

        /// <summary>The default of <see cref="CommandSettle"/> in milliseconds.</summary>
        public const int DefaultCommandSettleMs = 300;

        /// <summary>The default of <see cref="SwitchResend"/> in milliseconds.</summary>
        public const int DefaultSwitchResendMs = 5000;

        /// <summary>The default of <see cref="WriteStall"/> in milliseconds.</summary>
        public const int DefaultWriteStallMs = 2000;

        /// <summary>The default of <see cref="CloseWait"/> in milliseconds.</summary>
        public const int DefaultCloseWaitMs = 1000;

        /// <summary>The default of <see cref="ValueJoin"/> in milliseconds.</summary>
        public const int DefaultValueJoinMs = 500;

        /// <summary>How long a window is left alone after its knob was turned, so the config can catch up with the turn.</summary>
        public TimeSpan KnobHold { get; }

        /// <summary>How long after the last LED change the changed LEDs are sent once more, to cover a missed command.</summary>
        public TimeSpan LedVerify { get; }

        /// <summary>The time between two commands of the output test; the panel can drop a command sent right after another.</summary>
        public TimeSpan CommandSettle { get; }

        /// <summary>
        /// How long after the simulator loaded an aircraft the switch positions are sent to it again, because an aircraft
        /// may ignore switches while it is still loading.
        /// </summary>
        public TimeSpan SwitchResend { get; }

        /// <summary>How long the serial port may take to accept one command before the connection counts as lost.</summary>
        public TimeSpan WriteStall { get; }

        /// <summary>How long closing the serial port may keep the program waiting for the last commands.</summary>
        public TimeSpan CloseWait { get; }

        /// <summary>
        /// How long a value that comes in several messages (an ADF frequency) waits for the missing ones, before the part the
        /// panel stood on before is used.
        /// </summary>
        public TimeSpan ValueJoin { get; }

        public CpFlightTimingInfo(int knobHoldMs = DefaultKnobHoldMs, int ledVerifyMs = DefaultLedVerifyMs, int commandSettleMs = DefaultCommandSettleMs,
            int switchResendMs = DefaultSwitchResendMs, int writeStallMs = DefaultWriteStallMs, int closeWaitMs = DefaultCloseWaitMs,
            int valueJoinMs = DefaultValueJoinMs)
        {
            KnobHold = TimeSpan.FromMilliseconds(knobHoldMs);
            LedVerify = TimeSpan.FromMilliseconds(ledVerifyMs);
            CommandSettle = TimeSpan.FromMilliseconds(commandSettleMs);
            SwitchResend = TimeSpan.FromMilliseconds(switchResendMs);
            WriteStall = TimeSpan.FromMilliseconds(writeStallMs);
            CloseWait = TimeSpan.FromMilliseconds(closeWaitMs);
            ValueJoin = TimeSpan.FromMilliseconds(valueJoinMs);
        }
    }
}
