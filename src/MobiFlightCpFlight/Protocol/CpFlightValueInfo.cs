using System;
using System.Collections.Generic;
using System.Linq;
using MobiFlightCpFlight.Values;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// One piece of a value: a single offset in the <see cref="CpFlightOffsetStore"/>. A simple value (a NAV1
    /// frequency) has one part; a value that the module spreads over several offsets (an ADF frequency: the thousands
    /// and tenths digits in one offset, the other digits in another) has one part for each.
    /// </summary>
    public sealed class CpFlightValuePart
    {
        /// <summary>The role of the part inside its value, for example "Main" or "Extension". Empty for a single-part value.</summary>
        public string Name { get; }

        /// <summary>The FSUIPC style offset, for example 0x0350.</summary>
        public int Offset { get; }

        /// <summary>The size in bytes: 1, 2 or 4.</summary>
        public int Size { get; }

        /// <summary>How the raw number at the offset is to be read.</summary>
        public CpFlightValueEncoding Encoding { get; }

        /// <summary>The factor of a <see cref="CpFlightValueEncoding.Scaled"/> part. Null for every other encoding.</summary>
        public double? Scale { get; }

        public CpFlightValuePart(string name, int offset, int size, CpFlightValueEncoding encoding, double? scale = null)
        {
            Name = name ?? string.Empty;
            Offset = offset;
            Size = size;
            Encoding = encoding;
            Scale = scale;
        }
    }

    /// <summary>
    /// A named value a module exchanges with the host, as a device file describes it in its "Values" section.
    /// The device file only says where the value lives; the numbers themselves are held by the
    /// <see cref="CpFlightOffsetStore"/>.
    /// </summary>
    public sealed class CpFlightValueInfo
    {
        /// <summary>Unique name inside the device file, for example "NAV1 ACTIVE".</summary>
        public string Id { get; }

        /// <summary>The name shown to the user.</summary>
        public string Label { get; }

        /// <summary>Optional longer explanation, shown in the generated documentation.</summary>
        public string Description { get; }

        /// <summary>The offsets that make up the value. Never empty.</summary>
        public IReadOnlyList<CpFlightValuePart> Parts { get; }

        /// <summary>True when the value is spread over several offsets.</summary>
        public bool IsMultiPart => Parts.Count > 1;

        public CpFlightValueInfo(string id, string label, IEnumerable<CpFlightValuePart> parts, string description = "")
        {
            ArgumentNullException.ThrowIfNull(id);
            ArgumentNullException.ThrowIfNull(parts);

            Id = id;
            Label = label ?? id;
            Description = description ?? string.Empty;
            Parts = parts.ToList();

            if (Parts.Count == 0)
            {
                throw new ArgumentException($"The value '{id}' needs at least one part.", nameof(parts));
            }
        }
    }
}
