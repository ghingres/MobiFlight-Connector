using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Values
{
    /// <summary>
    /// A small, in-memory copy of the values the CPFlight modules exchange with the host, addressed by FSUIPC
    /// style offsets (NAV1 at 0x0350, NAV2 at 0x0352, and so on). The modules read and write these offsets over the
    /// panel link ("E0" messages); this store keeps the last value of each so the rest of the program can look at
    /// it and be told when it changes.
    /// <para>
    /// It is not the MobiFlight FSUIPC cache and never talks to FSUIPC or the simulator.
    /// </para>
    /// <para>
    /// The store is sparse: only offsets that a loaded device file declared (<see cref="Declare"/>) can hold a
    /// value. A write to any other offset is ignored and reported once. Two device files may declare the same
    /// offset only with the same size and encoding; otherwise the offset is reported and blocked for both.
    /// </para>
    /// <para>
    /// One instance is shared by all CPFlight modules and connections, and is passed in by its owner rather than
    /// reached through a static member. Values live in memory only: nothing is written to disk and everything is
    /// gone when the program ends. <see cref="Clear"/> forgets all values but keeps the declarations.
    /// </para>
    /// <para>
    /// All members are thread safe. Every change goes through one lock; <see cref="ValueChanged"/> is raised after
    /// the lock is released, so a subscriber may call back into the store.
    /// </para>
    /// </summary>
    public sealed class CpFlightOffsetStore
    {
        /// <summary>The highest offset FSUIPC style addressing can name (four hex digits).</summary>
        public const int MaxOffset = 0xFFFF;

        // One declared offset: what the device files agreed on, and the value if one was written.
        private sealed class Slot
        {
            public int Size;
            public CpFlightValueEncoding Encoding;
            public string Source;
            public bool Conflicted;
            public bool HasValue;
            public long Value;
        }

        private readonly Lock gate = new();
        private readonly Dictionary<int, Slot> slots = new();

        // Problems already reported, so a value that arrives many times a second is mentioned once.
        private readonly HashSet<string> reported = [];

        private readonly Action<string> reportProblem;

        /// <summary>
        /// Raised after a write that changed a value, and for the first write of an offset after the start or after
        /// <see cref="Clear"/>. Not raised by <see cref="Clear"/> itself. A subscriber that throws is reported and the
        /// remaining subscribers still run.
        /// </summary>
        public event EventHandler<CpFlightValueChangedEventArgs> ValueChanged;

        /// <param name="reportProblem">
        /// Receives one readable sentence for each problem (an undeclared offset, a wrong size, two files that
        /// disagree). The owner turns it into a log line. May be null.
        /// </param>
        public CpFlightOffsetStore(Action<string> reportProblem = null)
        {
            this.reportProblem = reportProblem;
        }

        /// <summary>
        /// Makes an offset known, as a device file does for each value it describes. Declaring the same offset again
        /// with the same size and encoding is harmless. A different size or encoding blocks the offset for every
        /// declarer and reports it once.
        /// </summary>
        /// <param name="offset">The offset, 0 to 0xFFFF.</param>
        /// <param name="size">The size in bytes: 1, 2 or 4.</param>
        /// <param name="encoding">How the raw value is to be read.</param>
        /// <param name="source">Where the declaration comes from, for example the device file name. Only used in messages.</param>
        /// <returns>True when the offset can hold values; false when the declaration was rejected or the offset is blocked.</returns>
        public bool Declare(int offset, int size, CpFlightValueEncoding encoding, string source)
        {
            source ??= "A device file";
            string problem = null;
            bool usable;

            lock (gate)
            {
                if (offset < 0 || offset > MaxOffset)
                {
                    problem = ReportOnce($"badoffset:{offset}", $"{source}: offset {offset} is not a valid offset (0 to {MaxOffset}), so it is ignored.");
                    usable = false;
                }
                else if (!IsValidSize(size))
                {
                    problem = ReportOnce($"badsize:{offset}:{size}", $"{source}: offset {FormatOffset(offset)} declares size {size}, but only 1, 2 or 4 bytes are supported, so it is ignored.");
                    usable = false;
                }
                else if (!slots.TryGetValue(offset, out var existing))
                {
                    slots[offset] = new Slot { Size = size, Encoding = encoding, Source = source };
                    usable = true;
                }
                else if (existing.Conflicted)
                {
                    usable = false;
                }
                else if (existing.Size == size && existing.Encoding == encoding)
                {
                    usable = true;
                }
                else
                {
                    // The two files disagree, so neither can be trusted: block the offset and drop what it held.
                    existing.Conflicted = true;
                    existing.HasValue = false;
                    problem = ReportOnce(
                        $"conflict:{offset}",
                        $"Offset {FormatOffset(offset)} is declared as {existing.Size} byte(s) {existing.Encoding} by {existing.Source} " +
                        $"and as {size} byte(s) {encoding} by {source}. Neither is applied.");
                    usable = false;
                }
            }

            Report(problem);
            return usable;
        }

        /// <summary>
        /// Declares every offset of every value that a device description lists in its "Values" section. Call it once
        /// for each loaded device file. Offsets that are rejected or conflict with another file are reported through
        /// the problem callback as usual.
        /// </summary>
        /// <returns>The number of offsets that can hold values afterwards.</returns>
        public int DeclareValuesOf(CpFlightDeviceDescription device)
        {
            ArgumentNullException.ThrowIfNull(device);

            var source = string.IsNullOrEmpty(device.SourceName) ? device.Model : Path.GetFileName(device.SourceName);
            var accepted = 0;

            foreach (var value in device.Values)
            {
                foreach (var part in value.Parts.Where(part => part.IsOffset))
                {
                    if (Declare(part.Offset, part.Size, part.Encoding, source)) accepted++;
                }
            }

            return accepted;
        }

        /// <summary>True when a device file declared the offset (even if it is blocked by a conflict).</summary>
        public bool IsDeclared(int offset)
        {
            lock (gate)
            {
                return slots.ContainsKey(offset);
            }
        }

        /// <summary>
        /// Stores the raw value a module wrote to an offset. The decimal number on the wire is the raw value as it
        /// is, for example 5152 for NAV1 114.20 (0x1420).
        /// </summary>
        /// <param name="offset">The offset that was written.</param>
        /// <param name="size">The size in bytes the message announced; it must match the declaration.</param>
        /// <param name="rawValue">The raw value. A value that fits the size as signed or as unsigned is accepted.</param>
        public CpFlightWriteResult Write(int offset, int size, long rawValue)
        {
            CpFlightValueChangedEventArgs changed = null;
            CpFlightWriteResult result;
            string problem = null;

            lock (gate)
            {
                if (!slots.TryGetValue(offset, out var slot))
                {
                    problem = ReportOnce($"undeclared:{offset}", $"A value was written to offset {FormatOffset(offset)}, but no loaded device file declares it, so it is ignored.");
                    result = CpFlightWriteResult.Undeclared;
                }
                else if (slot.Conflicted)
                {
                    result = CpFlightWriteResult.Conflicted;
                }
                else if (slot.Size != size)
                {
                    problem = ReportOnce(
                        $"size:{offset}:{size}",
                        $"A value of {size} byte(s) was written to offset {FormatOffset(offset)}, which {slot.Source} declares as {slot.Size} byte(s), so it is ignored.");
                    result = CpFlightWriteResult.SizeMismatch;
                }
                else if (!FitsSize(rawValue, size))
                {
                    problem = ReportOnce(
                        $"range:{offset}",
                        $"The value {rawValue} does not fit the {size} byte(s) of offset {FormatOffset(offset)}, so it is ignored.");
                    result = CpFlightWriteResult.OutOfRange;
                }
                else if (slot.HasValue && slot.Value == rawValue)
                {
                    result = CpFlightWriteResult.Unchanged;
                }
                else
                {
                    long? previous = slot.HasValue ? slot.Value : null;
                    slot.Value = rawValue;
                    slot.HasValue = true;
                    changed = new CpFlightValueChangedEventArgs(offset, size, rawValue, previous);
                    result = CpFlightWriteResult.Changed;
                }
            }

            Report(problem);
            if (changed is not null) RaiseValueChanged(changed);
            return result;
        }

        /// <summary>
        /// Reads the last raw value written to an offset. False when the offset is not declared, is blocked, or
        /// nothing was written since the start or the last <see cref="Clear"/>.
        /// </summary>
        public bool TryRead(int offset, out long rawValue)
        {
            lock (gate)
            {
                if (slots.TryGetValue(offset, out var slot) && !slot.Conflicted && slot.HasValue)
                {
                    rawValue = slot.Value;
                    return true;
                }
            }

            rawValue = 0;
            return false;
        }

        /// <summary>
        /// Forgets every value. The declared offsets stay, no change event is raised, and the next write to each
        /// offset counts as a change again even if it equals the value that was forgotten.
        /// </summary>
        public void Clear()
        {
            lock (gate)
            {
                foreach (var slot in slots.Values)
                {
                    slot.HasValue = false;
                    slot.Value = 0;
                }
            }
        }

        private static bool IsValidSize(int size) => size is 1 or 2 or 4;

        // A word of N bytes may be written as an unsigned number (0 to 2^N-1) or, for signed values, as a negative one
        // (-2^(N-1) and up). Both readings are accepted here; the encoding decides which one the layer above uses.
        private static bool FitsSize(long value, int size)
        {
            var bits = 8 * size;
            var minimum = -(1L << (bits - 1));
            var maximum = (1L << bits) - 1;
            return value >= minimum && value <= maximum;
        }

        private static string FormatOffset(int offset) => offset.ToString("X4");

        // Returns the text when this problem was not reported before (and remembers it), otherwise null.
        // Called with the lock held; the text is handed out afterwards by Report.
        private string ReportOnce(string key, string text) => reported.Add(key) ? text : null;

        // Hands a problem to the owner. Called without the lock, so a slow or failing callback cannot block the store.
        private void Report(string problem)
        {
            if (problem is null || reportProblem is null) return;

            try
            {
                reportProblem(problem);
            }
            catch (Exception)
            {
                // The report is the last resort: there is nowhere left to report that reporting failed, and the store must go on.
            }
        }

        // Each subscriber is called on its own, so one that throws is reported and cannot stop the others.
        private void RaiseValueChanged(CpFlightValueChangedEventArgs args)
        {
            var handlers = ValueChanged;
            if (handlers is null) return;

            foreach (var handler in handlers.GetInvocationList())
            {
                try
                {
                    ((EventHandler<CpFlightValueChangedEventArgs>)handler)(this, args);
                }
                catch (Exception ex)
                {
                    Report($"A subscriber of the value at offset {FormatOffset(args.Offset)} failed ({ex.GetType().Name}: {ex.Message}).");
                }
            }
        }
    }
}
