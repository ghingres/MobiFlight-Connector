using Microsoft.VisualStudio.TestTools.UnitTesting;
using MobiFlight;
using MobiFlight.Controllers;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Protocol;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightUnitTests.MobiFlight.Joysticks.CpFlight
{
    [TestClass]
    public class CpFlightJoystickDefinitionsTests
    {
        private const string PanelName = "CPFlight TEST1";
        private const string FileOnDisk = "Joysticks/custom/test1.joystick.json";

        private readonly List<(string Message, LogSeverity Severity)> logged = [];

        private static CpFlightDeviceDescription Device(CpFlightJoystickMode mode, string model = "TEST1", int outputCount = 1)
            => new(model, "Test panel", [],
                Enumerable.Range(1, outputCount).Select(number => new CpFlightOutputInfo($"OUTPUT {number}", new Dictionary<int, string> { [1] = $"L{number}" })), [],
                joystick: new CpFlightJoystickInfo(CpFlightJoystickInfo.InstanceNameFor(model), 0x0403, 0x6001, mode));

        private void AddTo(List<JoystickDefinition> definitions, Dictionary<JoystickDefinition, string> sourceFiles, params CpFlightDeviceDescription[] devices)
            => CpFlightJoystickDefinitions.AddTo(definitions, sourceFiles, devices, (message, severity) => logged.Add((message, severity)));

        #region AddTo

        [TestMethod]
        [DataRow(CpFlightJoystickMode.Use)]
        [DataRow(CpFlightJoystickMode.Override)]
        public void AddTo_ShouldAddTheGeneratedDefinitionAndKeepTheOthers_WhenNoFileDescribesThePanel(CpFlightJoystickMode mode)
        {
            // Arrange
            var other = new JoystickDefinition { InstanceName = "Octavi" };
            List<JoystickDefinition> definitions = [other];

            // Act
            AddTo(definitions, [], Device(mode));

            // Assert
            CollectionAssert.AreEqual(new[] { "Octavi", PanelName }, definitions.Select(definition => definition.InstanceName).ToArray());
            Assert.AreSame(other, definitions[0]);
        }

        [TestMethod]
        public void AddTo_ShouldKeepTheDefinitionOnDiskAndNameTheFile_WhenTheModeIsUse()
        {
            // Arrange
            var onDisk = new JoystickDefinition { InstanceName = PanelName };
            List<JoystickDefinition> definitions = [onDisk];

            // Act
            AddTo(definitions, new() { [onDisk] = FileOnDisk }, Device(CpFlightJoystickMode.Use));

            // Assert
            Assert.HasCount(1, definitions);
            Assert.AreSame(onDisk, definitions[0]);
            Assert.IsTrue(logged.Any(line => line.Severity == LogSeverity.Info && line.Message.Contains(FileOnDisk)));
        }

        [TestMethod]
        public void AddTo_ShouldReplaceEveryDefinitionOnDiskAndWarnWithTheFile_WhenTheModeIsOverride()
        {
            // Arrange
            var first = new JoystickDefinition { InstanceName = PanelName };
            var second = new JoystickDefinition { InstanceName = PanelName };
            List<JoystickDefinition> definitions = [first, second];

            // Act
            AddTo(definitions, new() { [first] = FileOnDisk, [second] = "other.joystick.json" }, Device(CpFlightJoystickMode.Override));

            // Assert
            Assert.HasCount(1, definitions);
            Assert.HasCount(1, definitions[0].Outputs);
            var warning = logged.Single(line => line.Severity == LogSeverity.Warn).Message;
            StringAssert.Contains(warning, FileOnDisk);
            StringAssert.Contains(warning, "other.joystick.json");
        }

        [TestMethod]
        public void AddTo_ShouldAddNothing_WhenTheDeviceHasNoJoystickBlock()
        {
            // Arrange
            List<JoystickDefinition> definitions = [];

            // Act
            AddTo(definitions, [], new CpFlightDeviceDescription("TEST1", "Test panel", [], [], []));

            // Assert
            Assert.IsEmpty(definitions);
        }

        [TestMethod]
        public void AddTo_ShouldLogTheErrorAndAddTheNextDevice_WhenOneDeviceCannotBeBuilt()
        {
            // Arrange: more than 255 outputs do not fit in a definition (the validator refuses them in a real file).
            List<JoystickDefinition> definitions = [];

            // Act
            AddTo(definitions, [], Device(CpFlightJoystickMode.Use, "BROKEN", outputCount: 300), Device(CpFlightJoystickMode.Use));

            // Assert
            Assert.AreEqual(PanelName, definitions.Single().InstanceName);
            Assert.IsTrue(logged.Any(line => line.Severity == LogSeverity.Error && line.Message.Contains("BROKEN")));
        }

        #endregion

        #region JoystickManager

        // Not in parallel: other tests replace the content of the shared device catalogue for a moment.
        [TestMethod]
        [DoNotParallelize]
        public void JoystickManager_ShouldOfferADefinitionForEveryModelAndModule_WhenNoJoystickFileIsShipped()
        {
            // Arrange
            var json = "{}";

            // Act
            var manager = new JoystickManager(new ControllerSettingsStore(() => json, updated => json = updated));

            // Assert
            var names = manager.Definitions.Select(definition => definition.InstanceName).Where(CpFlightMcp737.IsCpFlightDefinition).ToArray();
            CollectionAssert.AreEquivalent(new[] { "CPFlight MCP737EL", "CPFlight MCP737NG", "CPFlight MCP737PRO", "CPFlight CDU737PRO CAPT", "CPFlight CDU737PRO F/O", "CPFlight EFIS737 CAPT", "CPFlight EFIS737 F/O", "CPFlight NAV737 NAV1", "CPFlight NAV737 NAV2", "CPFlight COM737 COM1", "CPFlight COM737 COM2", "CPFlight ADF737 ADF1", "CPFlight ADF737 ADF2", "CPFlight ATC737", "CPFlight WXR737", "CPFlight ASP737 ASP1", "CPFlight ASP737 ASP1 NAV", "CPFlight ASP737 ASP2", "CPFlight ASP737 ASP2 NAV", "CPFlight RADAR737", "CPFlight CDU737 CAPT", "CPFlight CDU737 F/O", "CPFlight MIP737", "CPFlight FIRE737", "CPFlight CARGO737",
                "CPFlight MULTI737 MULTI1", "CPFlight MULTI737 MULTI1 HF", "CPFlight MULTI737 MULTI2", "CPFlight MULTI737 MULTI2 HF", "CPFlight MMNAV737 NAV1", "CPFlight MMNAV737 NAV2", "CPFlight TRIM737" }, names);
        }

        #endregion
    }
}
