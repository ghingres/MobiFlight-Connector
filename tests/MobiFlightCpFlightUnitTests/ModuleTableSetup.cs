using MobiFlightCpFlight.Tests;

namespace MobiFlightCpFlight.Protocol.Tests
{
    /// <summary>
    /// Loads the module table and the families (with the default model) of the shipped configuration file once, before any test runs. The program finds the file
    /// in the "Joysticks" folder next to it, which does not exist beside the test assembly, so the tests read the file
    /// from the repository instead. The table is only read by the tests, never changed, so tests that run in parallel
    /// can share it.
    /// </summary>
    [TestClass]
    public static class ModuleTableSetup
    {
        [AssemblyInitialize]
        public static void LoadModuleTable(TestContext context)
        {
            CpFlightModuleCatalog.Reload(TestDevices.DeviceFolder);
            Assert.IsEmpty(CpFlightModuleCatalog.Problems, string.Join(" ", CpFlightModuleCatalog.Problems));
            CpFlightFamilyCatalog.Reload(TestDevices.DeviceFolder);
            Assert.IsEmpty(CpFlightFamilyCatalog.Problems, string.Join(" ", CpFlightFamilyCatalog.Problems));
            Assert.IsNotEmpty(CpFlightModuleCatalog.All, "The module table of cpflight.config.json is empty.");
        }
    }
}
