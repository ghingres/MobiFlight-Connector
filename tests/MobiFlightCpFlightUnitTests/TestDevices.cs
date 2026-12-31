using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Tests
{
    /// <summary>Finds and loads the shipped device description files, so the tests run on the same data as the program.</summary>
    internal static class TestDevices
    {
        /// <summary>The folder of the repository that holds the shipped CPFlight device files and the schema.</summary>
        private const string DeviceFolderInRepository = "src/MobiFlightConnector/Joysticks/cpflight";

        private static readonly object Gate = new object();
        private static List<CpFlightDeviceDescription> cachedDevices;

        /// <summary>Absolute path of the folder with the shipped device description files.</summary>
        public static string DeviceFolder
        {
            get
            {
                var directory = new DirectoryInfo(AppContext.BaseDirectory);
                while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, DeviceFolderInRepository)))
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

        /// <summary>An output with the two commands of a plain LED, for example L1121 (off) and L0121 (on) for component 21.</summary>
        public static CpFlightOutputInfo Led(string id, int component, bool verifyAfterSend = true)
            => new(id, new Dictionary<int, string> { [0] = $"L11{component:D2}", [1] = $"L01{component:D2}" }, verifyAfterSend);

        /// <summary>The shipped MCP737EL description. Fails the test with the loader's problems when the file is broken.</summary>
        public static CpFlightDeviceDescription Mcp737el() => Load(CpFlightMcp737Models.El);

        /// <summary>The shipped description of a model (MCP737EL, MCP737NG or MCP737PRO). Fails the test when the files are broken or the model is missing.</summary>
        /// <param name="side">The side of a model that has sides, for example "FO"; null for the first one.</param>
        public static CpFlightDeviceDescription Load(string model, string side = null)
        {
            lock (Gate)
            {
                if (cachedDevices is null)
                {
                    List<string> problems = [];
                    var devices = CpFlightDeviceDescriptionLoader.LoadFolder(DeviceFolder, problems);
                    Assert.IsEmpty(problems, string.Join(" ", problems));
                    cachedDevices = devices;
                }

                return cachedDevices.First(device => device.Model == model && (side is null || device.SideId == side));
            }
        }
    }
}
