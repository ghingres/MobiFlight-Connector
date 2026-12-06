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
        private static List<CpFlightDeviceDescription> _devices;
        private static List<string> _problems = new List<string>();

        /// <summary>The problems found by the last load, one readable sentence each. Empty when everything loaded.</summary>
        public static IReadOnlyList<string> Problems
        {
            get
            {
                lock (Gate) { return _problems.ToList(); }
            }
        }

        /// <summary>The description for a model name reported by a panel, or null when no file describes it.</summary>
        public static CpFlightDeviceDescription Find(string model)
        {
            lock (Gate)
            {
                EnsureLoaded();
                return _devices.FirstOrDefault(device => device.Model == model);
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
                    return _devices.ToList();
                }
            }
        }

        /// <summary>Reads the description files again from <paramref name="folder"/>, replacing what was loaded.</summary>
        public static void Reload(string folder = DefaultFolder)
        {
            lock (Gate)
            {
                var problems = new List<string>();
                _devices = CpFlightDeviceDescriptionLoader.LoadFolder(folder, problems);
                _problems = problems;
            }
        }

        /// <summary>Replaces the catalog content without touching the disk. For tests.</summary>
        public static void Use(IEnumerable<CpFlightDeviceDescription> devices)
        {
            lock (Gate)
            {
                _devices = devices.ToList();
                _problems = new List<string>();
            }
        }

        private static void EnsureLoaded()
        {
            if (_devices != null) return;

            var problems = new List<string>();
            _devices = CpFlightDeviceDescriptionLoader.LoadFolder(DefaultFolder, problems);
            _problems = problems;
        }
    }
}
