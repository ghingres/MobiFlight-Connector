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

        /// <summary>
        /// The description for a model name reported by a panel, or null when no file describes it. For a model with sides it is
        /// the one of its first side.
        /// </summary>
        public static CpFlightDeviceDescription Find(string model)
        {
            lock (Gate)
            {
                EnsureLoaded();
                return loadedDevices.FirstOrDefault(device => device.Model == model);
            }
        }

        /// <summary>
        /// The description for one side of a model. Without a side it is the one of the first side, or of the model itself when it
        /// has no sides. Null when no file describes the model, or when the model has no such side.
        /// </summary>
        public static CpFlightDeviceDescription Find(string model, string side)
            => string.IsNullOrEmpty(side)
                ? Find(model)
                : FindSides(model).FirstOrDefault(device => string.Equals(device.SideId, side, StringComparison.OrdinalIgnoreCase));

        /// <summary>The descriptions of all sides of a model, in the order of its file; one for a model without sides, none for an unknown model.</summary>
        public static IReadOnlyList<CpFlightDeviceDescription> FindSides(string model)
            => All.Where(device => device.Model == model).ToList();

        /// <summary>All loaded descriptions. A model with sides is in it once for each side.</summary>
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
