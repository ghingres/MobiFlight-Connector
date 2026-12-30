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

        /// <summary>
        /// The file name of the device file that describes this module (for example <c>device.efis.json</c>). Empty
        /// while no file describes it. Not used by the protocol.
        /// </summary>
        public string Device { get; }

        /// <summary>
        /// More device files of the same module, each of which becomes a controller of its own. For a module with more knobs
        /// than the eight axes MobiFlight allows per controller, such as an audio panel. Empty for most modules.
        /// </summary>
        public IReadOnlyList<string> MoreDevices { get; }

        /// <summary>
        /// What the <c>{Name}</c> marks of the device file stand for in this module, for example Side = 1. It lets one
        /// file describe both EFIS panels. Empty when the file has no marks.
        /// </summary>
        public IReadOnlyDictionary<string, string> Placeholders { get; }

        /// <summary>
        /// True when a message that only this module sends shows that it is there, although the panel did not list it. False
        /// for a module whose messages another module, for which there is no device file, sends as well.
        /// </summary>
        public bool DetectByMessage { get; }

        public CpFlightModuleInfo(string id, string description, string device = "", IReadOnlyDictionary<string, string> placeholders = null,
            bool detectByMessage = true, IReadOnlyList<string> moreDevices = null)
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
            Device = device ?? string.Empty;
            Placeholders = placeholders ?? new Dictionary<string, string>();
            DetectByMessage = detectByMessage;
            MoreDevices = moreDevices ?? [];
        }
    }

    /// <summary>
    /// The modules a CPFlight panel chain can report in its <c>MOD485</c> message. The ids are not all the same
    /// length (<c>EFI1</c> has four characters, <c>BRTINT1</c> seven) and are written without any separator, so the
    /// parser needs this table to tell where one id ends and the next begins.
    /// <para>
    /// The table is data, not code: it is the <c>Modules</c> section of <c>cpflight.config.json</c> (see
    /// <see cref="CpFlightFamilyCatalog"/>), read once on first use and shared. The ids in that file were confirmed
    /// with CPFlight's TestCPflightHardware program (the tile that each id lit is named in its description; where the
    /// real module is not certain, only the tile is named). An id that is missing there is reported by
    /// <see cref="CpFlightModuleList"/> as unknown and ignored, so a new id only needs a new entry in the file.
    /// </para>
    /// </summary>
    public static class CpFlightModuleCatalog
    {
        /// <summary>The characters in front of the id of an upgraded module.</summary>
        public const string UpgradedPrefix = "M_";

        private static readonly object Gate = new object();

        // The loaded table, built together so a reader never sees the three views out of step. Null until first use.
        private static CpFlightModuleInfo[] modules;
        private static CpFlightModuleInfo[] modulesLongestFirst;
        private static Dictionary<string, CpFlightModuleInfo> modulesById;
        private static List<string> loadProblems = [];

        /// <summary>The problems found by the last load of the configuration file, one readable sentence each. Empty when it loaded.</summary>
        public static IReadOnlyList<string> Problems
        {
            get
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    return loadProblems.ToList();
                }
            }
        }

        /// <summary>Every module the table knows, in alphabetical order. Empty when the configuration file is missing or unusable (see <see cref="Problems"/>).</summary>
        public static IReadOnlyList<CpFlightModuleInfo> All
        {
            get
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    return modules;
                }
            }
        }

        /// <summary>Looks a module up by its id (case sensitive, exactly as written in <c>MOD485</c>).</summary>
        /// <returns>True when the id is in the table.</returns>
        public static bool TryGet(string id, out CpFlightModuleInfo module)
        {
            module = null;
            if (id is null) return false;

            lock (Gate)
            {
                EnsureLoaded();
                return modulesById.TryGetValue(id, out module);
            }
        }

        /// <summary>
        /// Finds the module whose id starts at <paramref name="position"/> in <paramref name="text"/>. When two ids
        /// both fit, the longer one wins.
        /// </summary>
        /// <returns>The module, or null when no known id starts there.</returns>
        public static CpFlightModuleInfo MatchAt(string text, int position)
        {
            if (text is null || position < 0 || position >= text.Length) return null;

            CpFlightModuleInfo[] candidates;
            lock (Gate)
            {
                EnsureLoaded();
                candidates = modulesLongestFirst;
            }

            foreach (var module in candidates)
            {
                if (text.AsSpan(position).StartsWith(module.Id.AsSpan(), StringComparison.Ordinal))
                {
                    return module;
                }
            }

            return null;
        }

        /// <summary>Reads the module table again from the configuration file below <paramref name="folder"/>, replacing what was loaded.</summary>
        public static void Reload(string folder = CpFlightDeviceCatalog.DefaultFolder)
        {
            List<string> problems = [];
            var config = CpFlightFamilyCatalog.LoadConfigFolder(folder, problems);

            lock (Gate)
            {
                Build(config.Modules);
                loadProblems = problems;
            }
        }

        /// <summary>Replaces the table without touching the disk. For tests.</summary>
        public static void Use(IEnumerable<CpFlightModuleInfo> newModules)
        {
            ArgumentNullException.ThrowIfNull(newModules);

            lock (Gate)
            {
                Build(newModules);
                loadProblems = [];
            }
        }

        // The caller holds the lock.
        private static void EnsureLoaded()
        {
            if (modules is not null) return;

            List<string> problems = [];
            var config = CpFlightFamilyCatalog.LoadConfigFolder(CpFlightDeviceCatalog.DefaultFolder, problems);
            Build(config.Modules);
            loadProblems = problems;
        }

        // The caller holds the lock. A duplicate id keeps the first entry; the configuration file's rules reject duplicates
        // before they get here, so this only matters for a table given to Use.
        private static void Build(IEnumerable<CpFlightModuleInfo> source)
        {
            var sorted = source.OrderBy(module => module.Id, StringComparer.Ordinal).ToArray();
            var index = new Dictionary<string, CpFlightModuleInfo>(StringComparer.Ordinal);
            foreach (var module in sorted)
            {
                index.TryAdd(module.Id, module);
            }

            // Longest id first, so a longer id is always tried before a shorter one that starts the same way.
            modulesLongestFirst = sorted.OrderByDescending(module => module.Id.Length).ThenBy(module => module.Id, StringComparer.Ordinal).ToArray();
            modulesById = index;
            modules = sorted;
        }
    }
}
