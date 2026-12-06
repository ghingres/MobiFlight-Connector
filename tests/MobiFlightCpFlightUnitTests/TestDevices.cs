using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Tests
{
    /// <summary>Finds and loads the shipped device description files, so the tests run on the same data as the program.</summary>
    internal static class TestDevices
    {
        /// <summary>The folder of the repository that holds the shipped CPFlight device files and the schema.</summary>
        private const string DeviceFolderInRepository = "src/MobiFlightConnector/Joysticks/cpflight";

        private static readonly object Gate = new object();
        private static CpFlightDeviceDescription _mcp737el;

        /// <summary>Absolute path of the folder with the shipped device description files.</summary>
        public static string DeviceFolder
        {
            get
            {
                var directory = new DirectoryInfo(AppContext.BaseDirectory);
                while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, DeviceFolderInRepository)))
                {
                    directory = directory.Parent;
                }

                Assert.IsNotNull(directory, $"Cannot find {DeviceFolderInRepository} above {AppContext.BaseDirectory}");
                return Path.Combine(directory.FullName, DeviceFolderInRepository);
            }
        }

        /// <summary>Absolute path of the repository root (the folder that holds src and docs).</summary>
        public static string RepositoryRoot
            => Path.GetFullPath(Path.Combine(DeviceFolder, "..", "..", "..", ".."));

        /// <summary>The shipped MCP737EL description. Fails the test with the loader's problems when the file is broken.</summary>
        public static CpFlightDeviceDescription Mcp737el()
        {
            lock (Gate)
            {
                if (_mcp737el != null) return _mcp737el;

                var problems = new List<string>();
                var devices = CpFlightDeviceDescriptionLoader.LoadFolder(DeviceFolder, problems);
                Assert.IsEmpty(problems, string.Join(" ", problems));
                _mcp737el = devices.Single(device => device.Model == Mcp737elModel.ModelName);
                return _mcp737el;
            }
        }
    }
}
