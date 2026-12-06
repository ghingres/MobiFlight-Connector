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
        DisplayValue   // V<nn><payload> - display value reported after an encoder detent
    }

    public sealed class CpFlightMessage
    {
        public CpFlightMessageKind Kind { get; set; }
        public string Raw { get; set; } = string.Empty;

        /// <summary>Key number (Key) or display index (DisplayValue).</summary>
        public int Id { get; set; }

        /// <summary>
        /// Model: model name. Serial: the serial. Manifest: the text after "MOD485" (module list, empty on a stand-alone EL).
        /// DisplayValue: the trimmed value text, e.g. "090", ".78", "+1500".
        /// </summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>Model only: three-digit firmware, e.g. "116".</summary>
        public string Firmware { get; set; } = string.Empty;
    }
}
