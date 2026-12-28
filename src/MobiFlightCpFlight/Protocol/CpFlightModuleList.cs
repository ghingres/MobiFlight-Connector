using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// The modules a panel chain reported in its <c>MOD485</c> message, split into the ids this program knows
    /// (<see cref="CpFlightModuleCatalog"/>) and the text it does not.
    /// <para>
    /// The ids follow each other without a separator and differ in length, so the text is read from left to right
    /// and at every position the longest known id that fits is taken. Text that no known id fits is not an error: it
    /// is collected in <see cref="UnknownIds"/> and skipped up to the next place where a known id starts, so one
    /// unfamiliar id cannot hide the ones behind it.
    /// </para>
    /// <para>
    /// When a chain reports both versions of a module (<c>NAV1</c> and <c>M_NAV1</c>), only the upgraded one is in
    /// use, as CPFlight's own TestCPflightHardware program shows it. <see cref="ActiveModules"/> holds the modules in
    /// use; <see cref="SupersededModules"/> holds the standard versions that an upgraded module replaced.
    /// </para>
    /// <para>The list never changes after it is built, so it can be shared between threads.</para>
    /// </summary>
    public sealed class CpFlightModuleList
    {
        /// <summary>A list with no modules, as a stand-alone panel (empty <c>MOD485</c>) reports.</summary>
        public static readonly CpFlightModuleList Empty = new(
            [],
            [],
            [],
            []);

        /// <summary>Every known module that was reported, in the order reported, without duplicates.</summary>
        public IReadOnlyList<CpFlightModuleInfo> Modules { get; }

        /// <summary>The reported modules that are in use: <see cref="Modules"/> without <see cref="SupersededModules"/>.</summary>
        public IReadOnlyList<CpFlightModuleInfo> ActiveModules { get; }

        /// <summary>The standard modules that were reported next to their upgraded version and are therefore not in use.</summary>
        public IReadOnlyList<CpFlightModuleInfo> SupersededModules { get; }

        /// <summary>The parts of the text that no known id matched, in the order found.</summary>
        public IReadOnlyList<string> UnknownIds { get; }

        /// <summary>True when no module was reported (known or unknown).</summary>
        public bool IsEmpty => Modules.Count == 0 && UnknownIds.Count == 0;

        private CpFlightModuleList(
            IReadOnlyList<CpFlightModuleInfo> modules,
            IReadOnlyList<CpFlightModuleInfo> activeModules,
            IReadOnlyList<CpFlightModuleInfo> supersededModules,
            IReadOnlyList<string> unknownIds)
        {
            Modules = modules;
            ActiveModules = activeModules;
            SupersededModules = supersededModules;
            UnknownIds = unknownIds;
        }

        /// <summary>True when the module was reported (even if an upgraded version replaced it).</summary>
        public bool IsReported(string id) => Modules.Any(module => module.Id == id);

        /// <summary>True when the module was reported and is in use (not replaced by its upgraded version).</summary>
        public bool IsActive(string id) => ActiveModules.Any(module => module.Id == id);

        /// <summary>
        /// Reads the text after <c>MOD485</c>. It never throws: text that cannot be understood ends up in
        /// <see cref="UnknownIds"/>, and a failure inside the parser is reported and gives the list found so far.
        /// </summary>
        /// <param name="manifestText">The text after <c>MOD485</c>, for example <c>EFI1EFI2NAV1M_NAV1</c>. May be null or empty.</param>
        /// <param name="report">
        /// Receives one readable sentence for each thing worth a log line (unknown ids, replaced modules, a failure).
        /// May be null. A callback that throws is ignored.
        /// </param>
        public static CpFlightModuleList Parse(string manifestText, Action<string> report = null)
        {
            var reported = new List<CpFlightModuleInfo>();
            var unknown = new List<string>();

            try
            {
                var text = (manifestText ?? string.Empty).Trim();
                var position = 0;

                while (position < text.Length)
                {
                    var module = CpFlightModuleCatalog.MatchAt(text, position);
                    if (module is not null)
                    {
                        // The same id twice is harmless; the first one counts.
                        if (!reported.Contains(module)) reported.Add(module);
                        position += module.Id.Length;
                        continue;
                    }

                    // No known id starts here: take characters until one does, and keep them as one unknown id.
                    var start = position;
                    position++;
                    while (position < text.Length && CpFlightModuleCatalog.MatchAt(text, position) is null)
                    {
                        position++;
                    }

                    unknown.Add(text.Substring(start, position - start));
                }
            }
            catch (Exception ex)
            {
                // Keep what was found so far; the caller still gets a usable list.
                SafeReport(report, $"The module list of the panel chain could not be read completely ({ex.GetType().Name}: {ex.Message}).");
            }

            // An upgraded module replaces the standard module of the same slot.
            var superseded = reported
                .Where(module => module.Variant == CpFlightModuleVariant.Standard &&
                                 reported.Any(other => other.Variant == CpFlightModuleVariant.Upgraded && other.Slot == module.Slot))
                .ToList();
            var active = reported.Where(module => !superseded.Contains(module)).ToList();

            if (unknown.Count > 0 && CpFlightModuleCatalog.All.Count == 0)
            {
                SafeReport(report, $"The module table is empty, so no module id can be recognised: {CpFlightFamilyCatalog.FileName} is missing or unusable.");
            }

            if (unknown.Count > 0)
            {
                SafeReport(report, $"The panel chain lists {unknown.Count} module id(s) this version does not know and ignores: {string.Join(", ", unknown)}.");
            }

            if (superseded.Count > 0)
            {
                SafeReport(report, $"The panel chain lists both versions of {string.Join(", ", superseded.Select(module => module.Slot))}; the upgraded module (M_) is used.");
            }

            return new CpFlightModuleList(reported, active, superseded, unknown);
        }

        // The report is the last resort: there is nowhere left to report that reporting failed, and parsing must go on.
        private static void SafeReport(Action<string> report, string text)
        {
            if (report is null) return;

            try
            {
                report(text);
            }
            catch (Exception)
            {
                // The report callback itself failed; ignore it.
            }
        }
    }
}
