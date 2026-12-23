namespace MobiFlightCpFlight.Values
{
    /// <summary>
    /// How the raw word stored at an offset is to be read. The offset store itself only keeps raw numbers; the
    /// encoding is declared by the device file so that two files describing the same offset can be checked for
    /// agreement, and so the layer above the store knows how to turn the raw number into a frequency, a flag set
    /// or a plain number.
    /// </summary>
    public enum CpFlightValueEncoding
    {
        /// <summary>A plain unsigned number.</summary>
        Unsigned,

        /// <summary>A plain two's complement signed number.</summary>
        Signed,

        /// <summary>
        /// Binary coded decimal: every nibble is one decimal digit. A NAV1 frequency of 114.20 is stored as 0x1420
        /// and sent over the wire as its decimal rendering, 5152.
        /// </summary>
        Bcd,

        /// <summary>A number that has to be multiplied or divided by a fixed factor given in the device file.</summary>
        Scaled,

        /// <summary>A set of independent on/off flags, one per bit.</summary>
        Bits
    }
}
