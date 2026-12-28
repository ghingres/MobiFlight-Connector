namespace MobiFlightCpFlight.Protocol
{
    public enum CpFlightMessageKind
    {
        Unknown,
        Hello,         // KCPF - first reply to Q001
        Model,         // CP<model><3-digit firmware>, e.g. CPMCP737EL116
        Serial,        // CHIAVE<serial> - device serial number (never log or commit)
        Manifest,      // MOD485[modules...] - end of the identity phase
        Key,           // K<nnn> - switch / button
        DisplayValue,  // V<nn><payload> - display value reported after an encoder detent
        OffsetValue    // E0<oooo><s><value> - a value at an FSUIPC style offset (radio panels)
    }

    public sealed class CpFlightMessage
    {
        public CpFlightMessageKind Kind { get; set; }
        public string Raw { get; set; } = string.Empty;

        /// <summary>Key: the whole message, for example "K021". DisplayValue: the start before the value, for example "V03". Empty for the rest.</summary>
        public string Command { get; set; } = string.Empty;

        /// <summary>
        /// Model: model name. Serial: the serial. Manifest: the text after "MOD485" (module list, empty on a stand-alone EL).
        /// DisplayValue: the trimmed value text, e.g. "090", ".78", "+1500".
        /// </summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>Model only: three-digit firmware, e.g. "116".</summary>
        public string Firmware { get; set; } = string.Empty;

        /// <summary>OffsetValue only: the offset, for example 0x0350.</summary>
        public int Offset { get; set; }

        /// <summary>OffsetValue only: the size of the value in bytes (1, 2 or 4).</summary>
        public int Size { get; set; }

        /// <summary>OffsetValue only: the raw number at the offset, for example 5152 (0x1420) for a BCD frequency of 114.20.</summary>
        public long RawValue { get; set; }
    }
}
