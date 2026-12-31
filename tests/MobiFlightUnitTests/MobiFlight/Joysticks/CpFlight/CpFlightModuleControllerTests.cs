using Microsoft.VisualStudio.TestTools.UnitTesting;
using MobiFlight;
using MobiFlight.Base;
using MobiFlight.Controllers;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MobiFlightUnitTests.MobiFlight.Joysticks.CpFlight
{
    /// <summary>Tests the modules chained to a panel: one connection, and a MobiFlight controller for the panel and for each module.</summary>
    [TestClass]
    public class CpFlightModuleControllerTests
    {
        private const string DeviceFolder = "src/MobiFlightConnector/Joysticks/cpflight";

        // A small EFIS file with every kind of input and one output.
        private const string EfisFile = """
            {
              "Model": "EFIS737", "Label": "EFIS {Name}",
              "Joystick": { "InstanceName": "CPFlight EFIS737 {Name}", "VendorId": "0x0403", "ProductId": "0x6001" },
              "Keys": [
                { "Command": "B0{Side}1", "Button": 1, "Label": "WXR", "Kind": "Momentary" },
                { "Command": "K048", "Button": 2, "Label": "MINS RST", "Kind": "Momentary" },
                { "Command": "M0{Side}1", "Button": 14, "Label": "APP", "Kind": "Position", "GroupLabel": "ND MODE" },
                { "Command": "M0{Side}3", "Button": 16, "Label": "MAP", "Kind": "Position", "GroupLabel": "ND MODE" },
                { "Command": "S0{Side}1", "Button": 19, "Label": "10", "Kind": "Position", "GroupLabel": "ND RANGE" },
                { "Command": "S0{Side}2", "Button": 20, "Label": "20", "Kind": "Position", "GroupLabel": "ND RANGE" },
                { "Command": "K1{Baro}2", "Button": 34, "Label": "IN", "Kind": "Position", "GroupLabel": "BARO REF" },
                { "Command": "K1{Baro}3", "Button": 35, "Label": "HPA", "Kind": "Position", "GroupLabel": "BARO REF" }
              ],
              "Encoders": [ { "Command": "{Knob}", "Label": "MINS", "Kind": "Relative", "AxisId": 48, "DecreaseButton": 36, "IncreaseButton": 37 } ],
              "Outputs": [ { "Id": "LIGHT", "States": { "0": "L1{Side}77", "1": "L0{Side}77" } } ]
            }
            """;

        // Read once: the schema library stops validating after 1,000 checks in one test run.
        private static readonly Lazy<(CpFlightDeviceDescription Panel, List<CpFlightModuleDevice> Modules)> descriptions = new(ReadDescriptions);

        private CpFlightFakePort port;
        private DateTime currentTime;
        private CpFlightMcp737 panel;
        private List<CpFlightModuleController> connected;
        private List<string> events;

        private static (CpFlightDeviceDescription, List<CpFlightModuleDevice>) ReadDescriptions()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, DeviceFolder))) directory = directory.Parent;
            Assert.IsNotNull(directory, $"Cannot find {DeviceFolder} above {AppContext.BaseDirectory}");

            var folder = Path.Combine(directory.FullName, DeviceFolder);
            var schema = CpFlightDeviceDescriptionLoader.LoadSchema(Path.Combine(folder, CpFlightDeviceDescriptionLoader.SchemaFileName));
            var panelFile = Path.Combine(folder, "device.mcp737el.json");

            return (CpFlightDeviceDescriptionLoader.Parse(File.ReadAllText(panelFile), schema, panelFile),
            [
                ReadModule(schema, "EFI1", side: "0", name: "CAPT", baro: "5", knob: "V10"),
                ReadModule(schema, "EFI2", side: "1", name: "F/O", baro: "6", knob: "V12")
            ]);
        }

        private static CpFlightModuleDevice ReadModule(Newtonsoft.Json.Schema.JSchema schema, string id, string side, string name, string baro, string knob)
        {
            var placeholders = new Dictionary<string, string> { ["Side"] = side, ["Name"] = name, ["Baro"] = baro, ["Knob"] = knob };
            var module = new CpFlightModuleInfo(id, "EFIS", "device.efis.json", placeholders);
            return new CpFlightModuleDevice(module, CpFlightDeviceDescriptionLoader.Parse(EfisFile, schema, id, module));
        }

        [TestInitialize]
        public void Setup()
        {
            port = new CpFlightFakePort();
            currentTime = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
            connected = [];
            events = [];

            var (panelDevice, modules) = descriptions.Value;
            panel = new CpFlightMcp737(CpFlightJoystickDefinitionBuilder.Build(panelDevice), new CpFlightEndpoint { Name = "1", Model = panelDevice.Model, Port = "COM5" },
                port, () => currentTime, panelDevice, knownModules: modules);
            panel.OnButtonPressed += (sender, e) => events.Add(Describe(e));
            panel.ModulesConnected += (sender, found) =>
            {
                foreach (var module in found)
                {
                    connected.Add(module);
                    module.OnButtonPressed += (source, e) => events.Add(Describe(e));
                    module.Connect(IntPtr.Zero);
                }
            };
        }

        // For example "EFI1 WXR 0": the last part of the serial, the label and the value (0 is a press, 1 a release).
        private static string Describe(InputEventArgs e) => $"{e.Controller.Serial.Split('-').Last()} {e.Device.Label} {e.Value}";

        private void Step(int ms, params string[] messages)
        {
            currentTime = currentTime.AddMilliseconds(ms);
            if (messages.Length > 0) port.Receive(messages);

            // As the poll timer does: the panel first, then its modules.
            panel.Update();
            connected.ToList().ForEach(module => module.Update());
        }

        private void Start(string moduleList, params string[] positions)
        {
            panel.Connect(IntPtr.Zero);
            Step(35, "KCPF");
            Step(15, "CPMCP737EL117");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485" + moduleList);
            Step(1960, ["K038", "K041", "K020", "K018", .. positions]);
            Step(600);
        }

        private void StartWithoutEvents(string moduleList, params string[] positions)
        {
            Start(moduleList, positions);
            events.Clear();
        }

        #region Finding the modules

        [TestMethod]
        public void Update_ShouldConnectOneControllerPerModule_WhenThePanelListsThem()
        {
            // Act
            Start("EFI2EFI1NAV1");

            // Assert: NAV1 has no device file, so it is left out. All have a name and a serial of their own.
            CollectionAssert.AreEquivalent(new[] { "CPFlight EFIS737 CAPT", "CPFlight EFIS737 F/O" }, connected.Select(module => module.Name).ToArray());
            CollectionAssert.AreEquivalent(new[] { "JS-CPFLIGHT-MCP737EL-1-EFI1", "JS-CPFLIGHT-MCP737EL-1-EFI2" }, connected.Select(module => module.Serial).ToArray());
            Assert.AreEqual("JS-CPFLIGHT-MCP737EL-1", panel.Serial);
        }

        [TestMethod]
        public void Update_ShouldConnectNoModule_WhenThePanelStandsAlone()
        {
            // Act
            Start(string.Empty);

            // Assert
            Assert.IsEmpty(connected);
        }

        [TestMethod]
        public void Update_ShouldConnectTheModule_WhenItIsNotListedButSendsACommandOnlyItHas()
        {
            // Arrange
            StartWithoutEvents(string.Empty);

            // Act
            Step(100, "B011");

            // Assert: the message that gave the module away counts as well.
            Assert.AreEqual("EFI2", connected.Single().ModuleId);
            CollectionAssert.AreEqual(new[] { "EFI2 WXR 0" }, events);
        }

        [TestMethod]
        public void Update_ShouldConnectNoModule_WhenBothModulesSendTheCommand()
        {
            // Arrange
            StartWithoutEvents(string.Empty);

            // Act: K048 is the same on both sides, so it does not tell which panel is there.
            Step(100, "K048");

            // Assert
            Assert.IsEmpty(connected);
            Assert.IsEmpty(events);
        }

        [TestMethod]
        public void Update_ShouldNotConnectTheModulesAgain_WhenThePanelStartsAgain()
        {
            // Arrange
            Start("EFI1EFI2");

            // Act
            panel.ResetPanel();
            Step(600);
            Step(35, "KCPF");
            Step(15, "CPMCP737EL117");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485EFI1EFI2");
            Step(1960, "K038", "K041");
            Step(600);

            // Assert
            Assert.HasCount(2, connected);
        }

        #endregion

        #region Messages

        [TestMethod]
        public void Update_ShouldGiveEachMessageToItsOwnController_WhenTwoModulesUseTheSameButtonNumbers()
        {
            // Arrange
            StartWithoutEvents("EFI1EFI2");

            // Act
            Step(100, "B001");
            Step(100, "B011");
            Step(100, "K021");
            Step(100);

            // Assert
            CollectionAssert.AreEqual(new[] { "EFI1 WXR 0", "EFI1 WXR 1", "EFI2 WXR 0", "EFI2 WXR 1", "1 N1 0", "1 N1 1" },
                events.OrderBy(text => text.StartsWith("EFI1", StringComparison.Ordinal) ? 0 : text.StartsWith("EFI2", StringComparison.Ordinal) ? 1 : 2).ToArray());
        }

        [TestMethod]
        public void Update_ShouldFireASharedButtonOnce_WhenBothModulesAreConnected()
        {
            // Arrange
            StartWithoutEvents("EFI2EFI1");

            // Act
            Step(100, "K048");
            Step(100);

            // Assert
            CollectionAssert.AreEqual(new[] { "EFI1 MINS RST 0", "EFI1 MINS RST 1" }, events);
        }

        [TestMethod]
        public void Update_ShouldGiveASharedButtonToTheOtherModule_WhenTheFirstWasShutDown()
        {
            // Arrange: this is what the joystick manager does with a controller the user switched off.
            StartWithoutEvents("EFI1EFI2");
            connected.Single(module => module.ModuleId == "EFI1").Shutdown();

            // Act
            Step(100, "K048", "B001");

            // Assert
            CollectionAssert.AreEqual(new[] { "EFI2 MINS RST 0" }, events);
        }

        [TestMethod]
        public void Update_ShouldGiveTheKnobValueToTheModule_WhenItsEncoderHasTheCommand()
        {
            // Arrange
            StartWithoutEvents("EFI1EFI2");

            // Act
            Step(100, "V121010");
            Step(100, "V03 090");

            // Assert: the button is released on the next update.
            CollectionAssert.AreEquivalent(new[] { "EFI2 MINS INC 0", "EFI2 MINS 10", "EFI2 MINS INC 1", "1 HEADING 90" }, events.Select(text => text.Replace("HDG", "HEADING")).ToArray());
        }

        #endregion

        #region Relative knobs

        [TestMethod]
        [DataRow("V101002", "EFI1 MINS INC 0", "EFI1 MINS 2", "EFI1 MINS INC 1")]
        [DataRow("V100010", "EFI1 MINS DEC 0", "EFI1 MINS -10", "EFI1 MINS DEC 1")]
        public void Update_ShouldPressTheButtonAndGiveTheStep_WhenTheKnobIsTurned(string message, params string[] expected)
        {
            // Arrange
            StartWithoutEvents("EFI1");

            // Act
            Step(100, message);
            Step(100);

            // Assert
            CollectionAssert.AreEqual(expected, events);
        }

        [TestMethod]
        public void Update_ShouldCountEveryStep_WhenEqualStepsArriveInOneUpdate()
        {
            // Arrange
            StartWithoutEvents("EFI1");

            // Act
            Step(100, "V101001", "V101001");
            Step(100);

            // Assert: the first press is released before the second.
            CollectionAssert.AreEqual(new[] { "EFI1 MINS INC 0", "EFI1 MINS 1", "EFI1 MINS INC 1", "EFI1 MINS INC 0", "EFI1 MINS 1", "EFI1 MINS INC 1" }, events);
        }

        [TestMethod]
        public void Retrigger_ShouldNotRepeatAStep_WhenAConfigStartsOrTheAircraftLoads()
        {
            // Arrange
            StartWithoutEvents("EFI1");
            Step(100, "V101010");
            Step(100);
            events.Clear();

            // Act
            connected.Single().Retrigger();
            connected.Single().ScheduleSwitchResend();
            Step(5100);
            Step(100);

            // Assert
            Assert.IsEmpty(events);
        }

        [TestMethod]
        [DataRow("V10 250")]
        [DataRow("V101000")]
        [DataRow("V102001")]
        public void Update_ShouldRaiseNothing_WhenTheMessageIsNoStep(string message)
        {
            // Arrange
            StartWithoutEvents("EFI1");

            // Act
            Step(100, message);
            Step(100);

            // Assert
            Assert.IsEmpty(events);
        }

        #endregion

        #region Selector positions

        [TestMethod]
        public void Update_ShouldPressThePositionsOfTheSelectors_WhenThePanelReportsThemAtItsStart()
        {
            // Act: the order in which a real chain mixes them with the switches of the MCP.
            Start("EFI1EFI2", "S001", "K163", "M003", "M013", "S012");

            // Assert
            CollectionAssert.IsSubsetOf(
                new[] { "EFI1 ND RANGE 10 0", "EFI1 ND MODE MAP 0", "EFI2 BARO REF HPA 0", "EFI2 ND MODE MAP 0", "EFI2 ND RANGE 20 0" }, events);
            Assert.IsFalse(events.Any(text => text.StartsWith("EFI", StringComparison.Ordinal) && text.EndsWith(" 1", StringComparison.Ordinal)), string.Join(", ", events));
        }

        [TestMethod]
        public void Update_ShouldReleaseTheOldPositionBeforeItPressesTheNewOne_WhenASelectorIsTurned()
        {
            // Arrange
            StartWithoutEvents("EFI1", "M003");

            // Act
            Step(100, "M001");

            // Assert
            CollectionAssert.AreEqual(new[] { "EFI1 ND MODE MAP 1", "EFI1 ND MODE APP 0" }, events);
        }

        [TestMethod]
        public void Update_ShouldRaiseNothing_WhenTheSamePositionIsReportedAgain()
        {
            // Arrange
            StartWithoutEvents("EFI1", "M003");

            // Act
            Step(100, "M003");
            Step(100);

            // Assert
            Assert.IsEmpty(events);
        }

        [TestMethod]
        public void Retrigger_ShouldPressTheCurrentPosition_WhenAConfigStarts()
        {
            // Arrange
            StartWithoutEvents("EFI1", "M003", "S001");
            Step(100, "S002");
            events.Clear();

            // Act
            connected.Single().Retrigger();
            Step(100);

            // Assert
            CollectionAssert.AreEquivalent(new[] { "EFI1 ND MODE MAP 0", "EFI1 ND RANGE 20 0" }, events);
        }

        [TestMethod]
        public void ScheduleSwitchResend_ShouldPressTheCurrentPosition_WhenTheAircraftHadTimeToLoad()
        {
            // Arrange
            StartWithoutEvents("EFI1", "M003");
            connected.Single().ScheduleSwitchResend();

            // Act
            Step(4900);
            var before = events.Count;
            Step(200);

            // Assert
            Assert.AreEqual(0, before);
            CollectionAssert.AreEqual(new[] { "EFI1 ND MODE MAP 0" }, events);
        }

        #endregion

        #region Outputs

        [TestMethod]
        public void SetOutputDeviceState_ShouldSendTheCommandOfThatModule_WhenThePanelIsReady()
        {
            // Arrange
            Start("EFI1EFI2");
            port.Written.Clear();

            // Act
            connected.Single(module => module.ModuleId == "EFI2").SetOutputDeviceState("LIGHT", 1);
            Step(20);

            // Assert
            CollectionAssert.AreEqual(new[] { "L0177" }, port.Written);
        }

        [TestMethod]
        public void Update_ShouldSendTheOutputOfAModuleAgain_WhenThePanelWasReset()
        {
            // Arrange
            Start("EFI1");
            connected.Single().SetOutputDeviceState("LIGHT", 1);
            Step(400);
            panel.ResetPanel();
            port.Written.Clear();

            // Act
            Step(600);
            Step(35, "KCPF");
            Step(15, "CPMCP737EL117");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485EFI1");
            Step(1960, "K038", "K041");

            // Assert
            Assert.Contains("L0077", port.Written);
        }

        #endregion

        #region Output test

        [TestMethod]
        public void FindTestTarget_ShouldSwitchTheOutputOfThatModule_WhenItIsTested()
        {
            // Arrange
            StartWithoutEvents("EFI1EFI2");
            var target = panel.FindTestTarget("EFI2");

            // Act
            var switchedOn = target.SetTestOutput("LIGHT", on: true);
            Step(1000);
            var afterOn = port.Written.ToList();
            target.EndOutputTest();
            Step(1000);

            // Assert: the module's own command goes out, and the light is off again when the test ends.
            Assert.AreEqual(CpFlightTestOutputResult.Ok, switchedOn);
            Assert.Contains("L0177", afterOn);
            Assert.DoesNotContain("L0077", afterOn);
            Assert.Contains("L1177", port.Written.Skip(afterOn.Count).ToList());
        }

        [TestMethod]
        public void FindTestTarget_ShouldGiveNothing_WhenTheModuleIsNotConnected()
        {
            // Arrange
            StartWithoutEvents("EFI1");

            // Act
            // Assert
            Assert.AreSame(panel, panel.FindTestTarget(null));
            Assert.AreSame(panel, panel.FindTestTarget(string.Empty));
            Assert.IsNull(panel.FindTestTarget("EFI2"));
        }

        [TestMethod]
        public void ResetPanel_ShouldEndTheOutputTestOfAModule_WhenOneIsRunning()
        {
            // Arrange
            StartWithoutEvents("EFI1");
            panel.FindTestTarget("EFI1").SetTestOutput("LIGHT", on: true);
            Step(1000);
            var before = port.Written.Count;

            // Act
            panel.ResetPanel();

            // Assert: the light goes off before the session ends, so it does not come back afterwards.
            Assert.Contains("L1077", port.Written.Skip(before).ToList());
        }

        #endregion

        #region Joining MobiFlight

        private static JoystickManager CreateManager(out ControllerSettingsStore store)
        {
            var json = "{}";
            store = new ControllerSettingsStore(() => json, updated => json = updated);
            return new JoystickManager(store);
        }

        [TestMethod]
        public void AddCpFlightModules_ShouldAddEveryModuleAsAJoystick_WhenNoneIsSwitchedOff()
        {
            // Arrange
            Start("EFI1EFI2");
            var manager = CreateManager(out _);

            // Act
            var added = manager.AddCpFlightModules(connected);

            // Assert
            Assert.AreEqual(2, added);
            CollectionAssert.AreEqual(new[] { "CPFlight EFIS737 CAPT", "CPFlight EFIS737 F/O" }, manager.GetJoysticks().Select(joystick => joystick.Name).ToArray());
        }

        [TestMethod]
        public void AddCpFlightModules_ShouldLeaveOutAndShutDownAModule_WhenTheUserSwitchedItOff()
        {
            // Arrange
            StartWithoutEvents("EFI1EFI2");
            var manager = CreateManager(out var store);
            var captain = connected.Single(module => module.ModuleId == "EFI1");
            store.RegisterDetectedController(captain.Serial, captain.Name, ControllerType.Joystick, []);
            store.SetEnabled(captain.Serial, false);

            // Act
            var added = manager.AddCpFlightModules(connected);
            Step(100, "B001", "B011");

            // Assert
            Assert.AreEqual(1, added);
            Assert.Contains(captain, manager.GetExcludedJoysticks());
            CollectionAssert.AreEqual(new[] { "EFI2 WXR 0" }, events);
        }

        [TestMethod]
        [DataRow("CPFlight EFIS737 F/O")]
        public void ControllerText_ShouldGiveBackTheNameAndTheSerial_WhenTheNameHasASlash(string name)
        {
            // Arrange: this is how MobiFlight writes a controller in a config.
            var text = name + SerialNumber.SerialSeparator + "JS-CPFLIGHT-MCP737EL-1-EFI2";

            // Act / Assert
            Assert.AreEqual(name, SerialNumber.ExtractControllerName(text));
            Assert.AreEqual("JS-CPFLIGHT-MCP737EL-1-EFI2", SerialNumber.ExtractSerial(text));
        }

        #endregion
    }
}
