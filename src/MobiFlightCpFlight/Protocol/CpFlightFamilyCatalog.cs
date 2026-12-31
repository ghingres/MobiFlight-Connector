using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Schema;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// The CPFlight configuration file (<c>cpflight.config.json</c>): which models belong to which family, the protocol of
    /// the family, the connection defaults and the device file of each model, and the module ids a panel chain can report
    /// in its <c>MOD485</c> message (read through <see cref="CpFlightModuleCatalog"/>). It sits next to the device
    /// description files and is read the same way (a JSON schema checks the shape, C# checks the rules between entries).
    /// The device files stay the place that says what a model can do; this file groups them, links them and says how to
    /// start a connection. The families are loaded once and shared, like <see cref="CpFlightDeviceCatalog"/>.
    /// </summary>
    public static class CpFlightFamilyCatalog
    {
        /// <summary>The catalogue file, searched for below the device folder.</summary>
        public const string FileName = "cpflight.config.json";

        /// <summary>The schema file of the catalogue, searched for below the device folder.</summary>
        public const string SchemaFileName = "cpflight-config.schema.json";

        /// <summary>The protocols that have code behind them. The schema lists the same keys.</summary>
        private static readonly string[] KnownProtocols = [CpFlightFamilyInfo.McpAsciiProtocol, CpFlightFamilyInfo.CduAsciiProtocol];

        private static readonly object Gate = new object();
        private static List<CpFlightFamilyInfo> loadedFamilies;
        private static string loadedDefaultModel = string.Empty;
        private static CpFlightChecklistOptions loadedChecklist = new();
        private static List<string> loadProblems = [];

        // The shapes of the file, read by Newtonsoft. The schema has already checked them.
        private sealed class CatalogFile
        {
            public string DefaultModel { get; set; }
            public List<FamilyEntry> Families { get; set; } = [];
            public List<ModuleEntry> Modules { get; set; } = [];
            public ChecklistEntry Checklist { get; set; } = new();
        }

        private sealed class ChecklistEntry
        {
            public int KnobClicks { get; set; } = CpFlightChecklistOptions.DefaultKnobClicks;
            public int HoldSeconds { get; set; } = CpFlightChecklistOptions.DefaultHoldSeconds;
        }

        private sealed class ModuleEntry
        {
            public string Id { get; set; }
            public string Description { get; set; }
            public string Device { get; set; }
            public Dictionary<string, string> Placeholders { get; set; } = [];
            public bool? DetectByMessage { get; set; }
            public List<string> MoreDevices { get; set; } = [];
        }

        private sealed class FamilyEntry
        {
            public string Id { get; set; }
            public string Label { get; set; }
            public string Protocol { get; set; }
            public List<ModelEntry> Models { get; set; } = [];
        }

        private sealed class ModelEntry
        {
            public string Model { get; set; }
            public string Device { get; set; }
            public int? BaudRate { get; set; }
            public TcpDefaultsEntry TcpDefaults { get; set; }
            public string Description { get; set; }
        }

        private sealed class TcpDefaultsEntry
        {
            public string Host { get; set; }
            public int? Port { get; set; }
        }

        /// <summary>The problems found by the last load, one readable sentence each. Empty when everything loaded.</summary>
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

        /// <summary>All families of the catalogue. Empty when the file is missing or unusable (see <see cref="Problems"/>).</summary>
        public static IReadOnlyList<CpFlightFamilyInfo> All
        {
            get
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    return loadedFamilies.ToList();
                }
            }
        }

        /// <summary>
        /// The model a new panel starts with (see <see cref="CpFlightConfig.DefaultModel"/>). Empty when the file is missing
        /// or unusable.
        /// </summary>
        public static string DefaultModel
        {
            get
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    return loadedDefaultModel;
                }
            }
        }

        /// <summary>The numbers the instructions of the guided checklist use (see <see cref="CpFlightConfig.Checklist"/>). Never null.</summary>
        public static CpFlightChecklistOptions Checklist
        {
            get
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    return loadedChecklist;
                }
            }
        }

        /// <summary>The family a model belongs to, or null when the catalogue does not list the model.</summary>
        public static CpFlightFamilyInfo FindFamilyOf(string model)
        {
            lock (Gate)
            {
                EnsureLoaded();
                return loadedFamilies.FirstOrDefault(family => family.Models.Any(entry => entry.Model == model));
            }
        }

        /// <summary>The catalogue entry of a model, or null when the catalogue does not list it.</summary>
        public static CpFlightFamilyModel FindModel(string model)
        {
            lock (Gate)
            {
                EnsureLoaded();
                return loadedFamilies.SelectMany(family => family.Models).FirstOrDefault(entry => entry.Model == model);
            }
        }

        /// <summary>Reads the catalogue again from <paramref name="folder"/>, replacing what was loaded.</summary>
        public static void Reload(string folder = CpFlightDeviceCatalog.DefaultFolder)
        {
            lock (Gate)
            {
                LoadFrom(folder);
            }
        }

        /// <summary>Replaces the catalogue content without touching the disk. For tests.</summary>
        /// <param name="defaultModel">The model a new panel starts with; null means the first model of the families.</param>
        public static void Use(IEnumerable<CpFlightFamilyInfo> families, string defaultModel = null)
        {
            ArgumentNullException.ThrowIfNull(families);

            lock (Gate)
            {
                var config = new CpFlightConfig(families, [], defaultModel);
                loadedFamilies = config.Families.ToList();
                loadedDefaultModel = config.DefaultModel;
                loadedChecklist = config.Checklist;
                loadProblems = [];
            }
        }

        private static void EnsureLoaded()
        {
            if (loadedFamilies is not null) return;

            LoadFrom(CpFlightDeviceCatalog.DefaultFolder);
        }

        // Replaces what was loaded with the file below the folder. Call with the gate held.
        private static void LoadFrom(string folder)
        {
            List<string> problems = [];
            var config = LoadConfigFolder(folder, problems);
            loadedFamilies = config.Families.ToList();
            loadedDefaultModel = config.DefaultModel;
            loadedChecklist = config.Checklist;
            loadProblems = problems;
        }

        /// <summary>
        /// Reads the catalogue file below <paramref name="folder"/>. Problems are added to <paramref name="problems"/>
        /// and an unusable file gives an empty list: the catalogue only adds information, so the dialog still works
        /// from the device files without it.
        /// </summary>
        public static List<CpFlightFamilyInfo> LoadFolder(string folder, List<string> problems)
            => LoadConfigFolder(folder, problems).Families.ToList();

        /// <summary>
        /// Reads the configuration file below <paramref name="folder"/>: the families and the module table. Problems are
        /// added to <paramref name="problems"/> and an unusable file gives <see cref="CpFlightConfig.Empty"/>.
        /// </summary>
        public static CpFlightConfig LoadConfigFolder(string folder, List<string> problems)
        {
            ArgumentNullException.ThrowIfNull(problems);

            if (!Directory.Exists(folder))
            {
                problems.Add($"The folder '{folder}' does not exist, so no CPFlight family catalogue was loaded.");
                return CpFlightConfig.Empty;
            }

            var catalogFile = Directory.GetFiles(folder, FileName, SearchOption.AllDirectories).FirstOrDefault();
            if (catalogFile is null)
            {
                problems.Add($"The family catalogue {FileName} was not found below '{folder}'. Models are listed without a family.");
                return CpFlightConfig.Empty;
            }

            var schemaFile = Directory.GetFiles(folder, SchemaFileName, SearchOption.AllDirectories).FirstOrDefault();
            if (schemaFile is null)
            {
                problems.Add($"The schema file {SchemaFileName} was not found below '{folder}', so {catalogFile} was not loaded.");
                return CpFlightConfig.Empty;
            }

            try
            {
                var schema = JSchema.Parse(File.ReadAllText(schemaFile));
                return ParseConfig(File.ReadAllText(catalogFile), schema, catalogFile);
            }
            catch (CpFlightDeviceDescriptionException ex)
            {
                problems.AddRange(ex.Problems.Select(problem => $"{catalogFile}: {problem}"));
            }
            catch (Exception ex)
            {
                // Reading the files or the schema can fail in several ways (locked file, bad schema keywords); all of
                // them mean the catalogue cannot be used.
                problems.Add($"{catalogFile} cannot be read: {ex.Message}");
            }

            return CpFlightConfig.Empty;
        }

        /// <summary>
        /// The names of the device files that the module table links, read without any check. The device files of the
        /// models are found by their name pattern, which the module files share, so the loader has to know which ones to
        /// leave out. Never throws: a file that cannot be read gives an empty set, and <see cref="LoadConfigFolder"/>
        /// reports why.
        /// </summary>
        internal static IReadOnlySet<string> FindModuleDeviceFiles(string folder)
        {
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var catalogFile = Directory.GetFiles(folder, FileName, SearchOption.AllDirectories).FirstOrDefault();
                if (catalogFile is null) return files;

                var modules = JObject.Parse(File.ReadAllText(catalogFile))["Modules"] as JArray;
                files.UnionWith((modules ?? []).OfType<JObject>()
                    .SelectMany(module => (module["MoreDevices"] as JArray ?? []).Append(module["Device"]))
                    .Select(device => (device as JValue)?.Value as string)
                    .Where(device => !string.IsNullOrEmpty(device)));
            }
            catch (Exception)
            {
                // LoadConfigFolder reads the same file and reports the problem; here it only means that no link is known.
                files.Clear();
            }

            return files;
        }

        /// <summary>
        /// Parses and checks the text of a catalogue file.
        /// Throws <see cref="CpFlightDeviceDescriptionException"/> listing every problem found.
        /// </summary>
        public static List<CpFlightFamilyInfo> Parse(string json, JSchema schema, string sourceName)
            => ParseConfig(json, schema, sourceName).Families.ToList();

        /// <summary>
        /// Parses and checks the text of a configuration file: the families and the module table.
        /// Throws <see cref="CpFlightDeviceDescriptionException"/> listing every problem found.
        /// </summary>
        public static CpFlightConfig ParseConfig(string json, JSchema schema, string sourceName)
        {
            ArgumentNullException.ThrowIfNull(schema);

            JObject document;
            try
            {
                document = JObject.Parse(json);
            }
            catch (JsonReaderException ex)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, [$"The file is not valid JSON: {ex.Message}"]);
            }

            if (!document.IsValid(schema, out IList<string> schemaErrors))
            {
                throw new CpFlightDeviceDescriptionException(sourceName, schemaErrors.ToList());
            }

            var file = document.ToObject<CatalogFile>();
            List<string> problems = [];
            CheckRules(file, problems);
            if (problems.Count > 0)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, problems);
            }

            var families = file.Families
                .Select(family => new CpFlightFamilyInfo(
                    family.Id,
                    family.Label,
                    family.Protocol,
                    family.Models.Select(entry => new CpFlightFamilyModel(
                        entry.Model,
                        entry.BaudRate,
                        entry.TcpDefaults is null ? null : new CpFlightTcpDefaults(entry.TcpDefaults.Host, entry.TcpDefaults.Port ?? 0),
                        entry.Description,
                        entry.Device))))
                .ToList();

            var modules = file.Modules
                .Select(module => new CpFlightModuleInfo(module.Id, module.Description, module.Device, module.Placeholders,
                    module.DetectByMessage ?? true, module.MoreDevices))
                .ToList();

            return new CpFlightConfig(families, modules, file.DefaultModel,
                new CpFlightChecklistOptions(file.Checklist.KnobClicks, file.Checklist.HoldSeconds));
        }

        // The rules between entries that a schema cannot express: unique ids, a model in one family only, known protocols,
        // and TCP defaults that are complete enough to be useful.
        private static void CheckRules(CatalogFile file, List<string> problems)
        {
            foreach (var duplicate in file.Families.GroupBy(family => family.Id).Where(group => group.Count() > 1))
            {
                problems.Add($"Duplicate family id {duplicate.Key}: it is used {duplicate.Count()} times, but must be unique.");
            }

            foreach (var duplicate in file.Families.SelectMany(family => family.Models).GroupBy(entry => entry.Model).Where(group => group.Count() > 1))
            {
                problems.Add($"Model {duplicate.Key} is listed {duplicate.Count()} times; a model belongs to one family only.");
            }

            if (file.DefaultModel is not null && !file.Families.SelectMany(family => family.Models).Any(entry => entry.Model == file.DefaultModel))
            {
                problems.Add($"DefaultModel is '{file.DefaultModel}', which no family lists.");
            }

            foreach (var family in file.Families.Where(family => !KnownProtocols.Contains(family.Protocol)))
            {
                problems.Add($"Family {family.Id} names the protocol '{family.Protocol}', which this program does not know. Known: {string.Join(", ", KnownProtocols)}.");
            }

            foreach (var duplicate in file.Modules.GroupBy(module => module.Id, StringComparer.Ordinal).Where(group => group.Count() > 1))
            {
                problems.Add($"Module id {duplicate.Key} is listed {duplicate.Count()} times, but must be unique.");
            }

            foreach (var duplicate in file.Families.SelectMany(family => family.Models).Where(entry => !string.IsNullOrEmpty(entry.Device))
                         .GroupBy(entry => entry.Device, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            {
                problems.Add($"The device file {duplicate.Key} is linked from {duplicate.Count()} models; each model has its own device file.");
            }

            foreach (var module in file.Modules.Where(module => string.IsNullOrEmpty(module.Device) && module.Placeholders.Count > 0))
            {
                problems.Add($"Module {module.Id} has Placeholders but no Device; they are filled into a device file, so name one.");
            }

            foreach (var module in file.Modules.Where(module => string.IsNullOrEmpty(module.Device) && module.DetectByMessage is not null))
            {
                problems.Add($"Module {module.Id} has DetectByMessage but no Device; without a device file no message can show that it is there.");
            }

            foreach (var module in file.Modules.Where(module => string.IsNullOrEmpty(module.Device) && module.MoreDevices.Count > 0))
            {
                problems.Add($"Module {module.Id} has MoreDevices but no Device; put the first file in Device.");
            }

            var modelFiles = file.Families.SelectMany(family => family.Models).Where(entry => !string.IsNullOrEmpty(entry.Device))
                .Select(entry => entry.Device).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (module, deviceFile) in file.Modules.SelectMany(module => module.MoreDevices.Prepend(module.Device).Select(deviceFile => (module, deviceFile)))
                         .Where(link => !string.IsNullOrEmpty(link.deviceFile) && modelFiles.Contains(link.deviceFile)))
            {
                problems.Add($"Module {module.Id} links the device file {deviceFile}, which already belongs to a model; a chained module has its own file.");
            }

            foreach (var entry in file.Families.SelectMany(family => family.Models).Where(entry => entry.TcpDefaults is not null && entry.TcpDefaults.Port is null))
            {
                problems.Add($"Model {entry.Model} has TcpDefaults without a Port; give the port or leave TcpDefaults out.");
            }
        }
    }
}
