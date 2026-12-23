using System;

namespace MobiFlightCpFlight.Values
{
    /// <summary>Tells a subscriber that the raw value at an offset changed.</summary>
    public sealed class CpFlightValueChangedEventArgs : EventArgs
    {
        /// <summary>The offset that was written, for example 0x0350 for NAV1.</summary>
        public int Offset { get; }

        /// <summary>The declared size of the offset in bytes: 1, 2 or 4.</summary>
        public int Size { get; }

        /// <summary>The new raw value.</summary>
        public long Value { get; }

        /// <summary>The raw value before, or null when nothing was stored since the start or the last clear.</summary>
        public long? PreviousValue { get; }

        public CpFlightValueChangedEventArgs(int offset, int size, long value, long? previousValue)
        {
            Offset = offset;
            Size = size;
            Value = value;
            PreviousValue = previousValue;
        }
    }
}
