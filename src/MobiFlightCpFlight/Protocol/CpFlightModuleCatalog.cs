using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Which version of a module a panel chain reports. CPFlight builds some modules in two versions, the original
    /// one and an upgraded one, and the upgraded one is reported with an "M_" in front of the id
    /// (<c>NAV1</c> and <c>M_NAV1</c>). Both versions occupy the same position in the cockpit, so only one of them
    /// is in use at a time.
    /// </summary>
    public enum CpFlightModuleVariant
    {
        /// <summary>The original module, reported with its plain id (for example <c>NAV1</c>).</summary>
        Standard,

        /// <summary>The upgraded module, reported with the "M_" prefix (for example <c>M_NAV1</c>).</summary>
        Upgraded
    }

    /// <summary>
    /// One kind of module that the <c>MOD485</c> message of a panel chain can name, for example <c>EFI1</c>, <c>ASP2</c>
    /// or <c>M_NAV1</c>. The slot and the variant are worked out from the id: the slot is the id without the "M_"
    /// prefix, so <c>NAV1</c> and <c>M_NAV1</c> share the slot <c>NAV1</c>.
    /// </summary>
    public sealed class CpFlightModuleInfo
    {
        /// <summary>The id exactly as the panel chain writes it in <c>MOD485</c>, for example <c>M_NAV1</c>.</summary>
        public string Id { get; }

        /// <summary>
        /// The cockpit position the module occupies. A standard module and its upgraded version share one slot
        /// (<c>NAV1</c> and <c>M_NAV1</c> are both slot <c>NAV1</c>).
        /// </summary>
        public string Slot { get; }

        /// <summary>Whether this is the original module or its upgraded version.</summary>
        public CpFlightModuleVariant Variant { get; }

        /// <summary>A short, readable description of the module. Not used by the protocol.</summary>
        public string Description { get; }

        public CpFlightModuleInfo(string id, string description)
        {
            ArgumentException.ThrowIfNullOrEmpty(id);

            Id = id;
            Variant = id.StartsWith(CpFlightModuleCatalog.UpgradedPrefix, StringComparison.Ordinal)
                ? CpFlightModuleVariant.Upgraded
                : CpFlightModuleVariant.Standard;
            Slot = Variant == CpFlightModuleVariant.Upgraded
                ? id.Substring(CpFlightModuleCatalog.UpgradedPrefix.Length)
                : id;
            Description = description ?? string.Empty;
        }
    }

    /// <summary>
    /// The modules a CPFlight panel chain is known to report in its <c>MOD485</c> message. The ids are not all the same
    /// length (<c>EFI1</c> has four characters, <c>BRTINT1</c> seven) and are written without any separator, so the
    /// parser needs this table to tell where one id ends and the next begins.
    /// <para>
    /// Source of the table: ids confirmed with CPFlight's TestCPflightHardware program (the tile that each id lit is
    /// named in its description; where the real module is not certain, only the tile is named). Ids that the test
    /// program rejected (<c>WXR_</c>, <c>WXR1</c>, <c>VHF1</c>, <c>VHF2</c>, <c>DME1</c>, <c>DME2</c>) are not listed.
    /// An id that is missing here is reported by <see cref="CpFlightModuleList"/> as unknown and ignored, so a new
    /// id only needs a new line in this table.
    /// </para>
    /// </summary>
    public static class CpFlightModuleCatalog
    {
        /// <summary>The characters in front of the id of an upgraded module.</summary>
        public const string UpgradedPrefix = "M_";

        private static readonly CpFlightModuleInfo[] modules =
        [
            new("ADF1", "ADF radio panel 1"),
            new("ADF2", "ADF radio panel 2"),
            new("ASP1", "Audio selector panel 1"),
            new("ASP2", "Audio selector panel 2"),
            new("BRT2", "Module BRT2 (the SELCAL strip tile in TestCPflightHardware)"),
            new("BRTINT1", "Module BRTINT1 (the stabilizer trim and flight deck door tile in TestCPflightHardware)"),
            new("CARGO", "Module CARGO (small centre tile in the COM row of TestCPflightHardware)"),
            new("CDU1", "Control display unit 1 (captain)"),
            new("CDU2", "Control display unit 2 (first officer)"),
            new("COM1", "COM radio panel 1"),
            new("COM2", "COM radio panel 2"),
            new("EFI1", "EFIS control panel 1 (captain)"),
            new("EFI2", "EFIS control panel 2 (first officer)"),
            new("FIRE", "Module FIRE (the \"1 APU 2\" tile in TestCPflightHardware)"),
            new("MIP1", "Main instrument panel 1 (shows as five tiles in TestCPflightHardware)"),
            new("M_NAV1", "NAV radio panel 1, upgraded version (replaces NAV1)"),
            new("M_NAV2", "NAV radio panel 2, upgraded version (replaces NAV2)"),
            new("M_VHF1", "Upgraded module M_VHF1 (green display tile under COM1; no standard version is known)"),
            new("M_VHF2", "Upgraded module M_VHF2 (green display tile under COM2; no standard version is known)"),
            new("NAV1", "NAV radio panel 1"),
            new("NAV2", "NAV radio panel 2"),
            new("RADAR", "Module RADAR (centre tile below CARGO in TestCPflightHardware)"),
            new("TRIM", "Module TRIM (the blue display tile in TestCPflightHardware)"),
            new("WXR2", "Module WXR2 (centre tile in the NAV row of TestCPflightHardware)"),
            new("XPND", "Transponder panel")
        ];

        private static readonly Dictionary<string, CpFlightModuleInfo> modulesById = BuildIndex();

        // The same modules, longest id first, so a longer id is always tried before a shorter one that starts the same way.
        private static readonly CpFlightModuleInfo[] modulesLongestFirst =
            modules.OrderByDescending(module => module.Id.Length).ThenBy(module => module.Id, StringComparer.Ordinal).ToArray();

        /// <summary>Every module the table knows, in alphabetical order.</summary>
        public static IReadOnlyList<CpFlightModuleInfo> All => modules;

        /// <summary>Looks a module up by its id (case sensitive, exactly as written in <c>MOD485</c>).</summary>
        /// <returns>True when the id is in the table.</returns>
        public static bool TryGet(string id, out CpFlightModuleInfo module)
        {
            module = null;
            return id is not null && modulesById.TryGetValue(id, out module);
        }

        /// <summary>
        /// Finds the module whose id starts at <paramref name="position"/> in <paramref name="text"/>. When two ids
        /// both fit, the longer one wins.
        /// </summary>
        /// <returns>The module, or null when no known id starts there.</returns>
        public static CpFlightModuleInfo MatchAt(string text, int position)
        {
            if (text is null || position < 0 || position >= text.Length) return null;

            foreach (var module in modulesLongestFirst)
            {
                if (text.AsSpan(position).StartsWith(module.Id.AsSpan(), StringComparison.Ordinal))
                {
                    return module;
                }
            }

            return null;
        }

        // Built once. A duplicate id in the table above keeps the first entry instead of throwing; the unit test
        // "Catalog_ShouldHaveUniqueIds" is what catches such a mistake.
        private static Dictionary<string, CpFlightModuleInfo> BuildIndex()
        {
            var index = new Dictionary<string, CpFlightModuleInfo>(StringComparer.Ordinal);
            foreach (var module in modules)
            {
                index.TryAdd(module.Id, module);
            }

            return index;
        }
    }
}
