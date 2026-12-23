using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// The CPFlight device descriptions found on disk, loaded once and shared. MobiFlight's own definitions work the
    /// same way: loose files in the "Joysticks" folder that are read at start-up.
    /// </summary>
    public static class CpFlightDeviceCatalog
    {
        /// <summary>The folder searched by default, relative to the working directory like MobiFlight's own definitions.</summary>
        public const string DefaultFolder = "Joysticks";

        private static readonly object Gate = new object();
        private static List<CpFlightDeviceDescription> loadedDevices;
        private static List<string> loadProblems = [];

        /// <summary>The problems found by the last load, one readable sentence each. Empty when everything loaded.</summary>
        public static IReadOnlyList<string> Problems
        {
            get
            {
                lock (Gate) { return loadProblems.ToList(); }
            }
        }

        /// <summary>The description for a model name reported by a panel, or null when no file describes it.</summary>
        public static CpFlightDeviceDescription Find(string model)
        {
            lock (Gate)
            {
                EnsureLoaded();
                return loadedDevices.FirstOrDefault(device => device.Model == model);
            }
        }

        /// <summary>All loaded descriptions.</summary>
        public static IReadOnlyList<CpFlightDeviceDescription> All
        {
            get
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    return loadedDevices.ToList();
                }
            }
        }

        /// <summary>Reads the description files again from <paramref name="folder"/>, replacing what was loaded.</summary>
        public static void Reload(string folder = DefaultFolder)
        {
            lock (Gate)
            {
                List<string> problems = [];
                loadedDevices = CpFlightDeviceDescriptionLoader.LoadFolder(folder, problems);
                loadProblems = problems;
            }
        }

        /// <summary>Replaces the catalog content without touching the disk. For tests.</summary>
        public static void Use(IEnumerable<CpFlightDeviceDescription> devices)
        {
            ArgumentNullException.ThrowIfNull(devices);

            lock (Gate)
            {
                loadedDevices = devices.ToList();
                loadProblems = [];
            }
        }

        private static void EnsureLoaded()
        {
            if (loadedDevices is not null) return;

            List<string> problems = [];
            loadedDevices = CpFlightDeviceDescriptionLoader.LoadFolder(DefaultFolder, problems);
            loadProblems = problems;
        }
    }
}
