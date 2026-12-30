using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Schema;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// A chained module together with what it has: its keys, encoders, outputs and displays, with every placeholder filled in.
    /// A module with several device files has one of these for each file.
    /// </summary>
    public sealed class CpFlightModuleDevice
    {
        /// <summary>
        /// The id of the controller: the id of the module for its first device file ("ASP1"), and with the number of the file
        /// for the next ones ("ASP1-2"). Saved configs find a controller by it.
        /// </summary>
        public string Id { get; }

        /// <summary>The entry of the module table.</summary>
        public CpFlightModuleInfo Module { get; }

        /// <summary>The description read from the module's device file.</summary>
        public CpFlightDeviceDescription Device { get; }

        /// <param name="module">The entry of the module table.</param>
        /// <param name="device">The description read from one of its device files.</param>
        /// <param name="fileNumber">Which of the module's device files it is, counted from 1.</param>
        public CpFlightModuleDevice(CpFlightModuleInfo module, CpFlightDeviceDescription device, int fileNumber = 1)
        {
            ArgumentNullException.ThrowIfNull(module);
            ArgumentNullException.ThrowIfNull(device);

            Id = fileNumber == 1 ? module.Id : $"{module.Id}-{fileNumber}";
            Module = module;
            Device = device;
        }
    }

    /// <summary>
    /// The chained modules this program can drive: every entry of the module table that links a device file. A file is read
    /// once for each module that links it, with the placeholders of that module. Loaded once and shared, like
    /// <see cref="CpFlightDeviceCatalog"/>, which holds the models a user can pick.
    /// </summary>
    public static class CpFlightModuleDeviceCatalog
    {
        private static readonly object Gate = new object();
        private static List<CpFlightModuleDevice> loadedModules;
        private static List<string> loadProblems = [];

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

        /// <summary>Every module with a usable device file, in the order of the ids, so EFI1 comes before EFI2.</summary>
        public static IReadOnlyList<CpFlightModuleDevice> All
        {
            get
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    return loadedModules.ToList();
                }
            }
        }

        // The caller holds the lock.
        private static void EnsureLoaded()
        {
            if (loadedModules is not null) return;

            List<string> problems = [];
            loadedModules = LoadFolder(CpFlightDeviceCatalog.DefaultFolder, problems);
            loadProblems = problems;
        }

        /// <summary>
        /// Reads the device file of every module that links one. A module whose file is missing or wrong is left out and
        /// reported in <paramref name="problems"/>; the others still load.
        /// </summary>
        /// <param name="folder">The folder to search, including its sub-folders.</param>
        /// <param name="problems">Receives one sentence per problem, each naming the module or the file.</param>
        public static List<CpFlightModuleDevice> LoadFolder(string folder, List<string> problems)
        {
            ArgumentNullException.ThrowIfNull(problems);

            var linkedModules = CpFlightFamilyCatalog.LoadConfigFolder(folder, problems).Modules
                .Where(module => module.Device.Length > 0)
                .OrderBy(module => module.Id, StringComparer.Ordinal)
                .ToList();
            List<CpFlightModuleDevice> modules = [];
            if (linkedModules.Count == 0) return modules;

            try
            {
                var schemaFile = Directory.GetFiles(folder, CpFlightDeviceDescriptionLoader.SchemaFileName, SearchOption.AllDirectories).FirstOrDefault();
                if (schemaFile is null)
                {
                    problems.Add($"The schema file {CpFlightDeviceDescriptionLoader.SchemaFileName} was not found below '{folder}', so no module was loaded.");
                    return modules;
                }

                var schema = CpFlightDeviceDescriptionLoader.LoadSchema(schemaFile);
                foreach (var module in linkedModules)
                {
                    var fileNumber = 1;
                    foreach (var deviceFile in module.MoreDevices.Prepend(module.Device))
                    {
                        LoadModule(folder, module, deviceFile, fileNumber++, schema, modules, problems);
                    }
                }
            }
            catch (Exception ex)
            {
                // The schema is unusable or the folder cannot be searched: the panel itself still works without its modules.
                problems.Add($"The device files of the modules cannot be loaded: {ex.Message}");
            }

            return modules;
        }

        private static void LoadModule(string folder, CpFlightModuleInfo module, string fileName, int fileNumber, JSchema schema,
            List<CpFlightModuleDevice> modules, List<string> problems)
        {
            try
            {
                var deviceFile = Directory.GetFiles(folder, fileName, SearchOption.AllDirectories).FirstOrDefault();
                if (deviceFile is null)
                {
                    problems.Add($"Module {module.Id}: its device file {fileName} was not found below '{folder}'.");
                    return;
                }

                var device = CpFlightDeviceDescriptionLoader.Parse(File.ReadAllText(deviceFile), schema, $"{deviceFile} (module {module.Id})", module);

                // MobiFlight finds a definition by its name, so two modules with one name would share their labels.
                var sameName = device.Joystick is null ? null : modules.FirstOrDefault(other => other.Device.Joystick?.InstanceName == device.Joystick.InstanceName);
                if (sameName is not null)
                {
                    problems.Add($"Module {module.Id}: its InstanceName '{device.Joystick.InstanceName}' is already used by module {sameName.Module.Id}; put a placeholder in the name.");
                    return;
                }

                modules.Add(new CpFlightModuleDevice(module, device, fileNumber));
            }
            catch (CpFlightDeviceDescriptionException ex)
            {
                problems.AddRange(ex.Problems.Select(problem => $"Module {module.Id} ({fileName}): {problem}"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"Module {module.Id}: its device file {fileName} cannot be read: {ex.Message}");
            }
        }
    }
}
