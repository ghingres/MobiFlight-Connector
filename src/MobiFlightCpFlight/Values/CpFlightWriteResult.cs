namespace MobiFlightCpFlight.Values
{
    /// <summary>What <see cref="CpFlightOffsetStore.Write"/> did with a value.</summary>
    public enum CpFlightWriteResult
    {
        /// <summary>The value was stored and differs from the one before (or none was stored since the last clear).</summary>
        Changed,

        /// <summary>The value was stored and equals the one already there. No change event was raised.</summary>
        Unchanged,

        /// <summary>No loaded device file declares this offset, so the value was ignored.</summary>
        Undeclared,

        /// <summary>The write has another size than the device file declares, so the value was ignored.</summary>
        SizeMismatch,

        /// <summary>The value does not fit in the declared size, so it was ignored.</summary>
        OutOfRange,

        /// <summary>Two device files declare this offset differently, so neither is applied and the value was ignored.</summary>
        Conflicted
    }
}
