using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests;
using MobiFlightCpFlight.Tests.Mocks;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Schema;

namespace MobiFlightCpFlight.Protocol.Tests
{
    /// <summary>Tests the device files of chained modules: placeholders, selector positions, the link in the module table, and the session that passes their messages on.</summary>
    [TestClass]
    public class ModuleDeviceTests
    {
        private const string PositionKeys = """
            { "Command": "M0{Side}1", "Button": 1, "Label": "APP", "Kind": "Position", "GroupLabel": "ND MODE" },
            { "Command": "M0{Side}2", "Button": 2, "Label": "VOR", "Kind": "Position", "GroupLabel": "ND MODE" }
            """;

        private static readonly CpFlightModuleInfo FirstOfficer = Module("EFI2", ("Side", "1"), ("Name", "F/O"));

        private static CpFlightModuleInfo Module(string id, params (string Name, string Value)[] placeholders)
            => new(id, "EFIS", "device.efis.json", placeholders.ToDictionary(entry => entry.Name, entry => entry.Value));

        private static string EfisJson(string keys = PositionKeys, string instanceName = "CPFlight EFIS737 {Name}")
            => """{ "$comment": "{Ignored}", "Model": "EFIS737", "Label": "EFIS {Name}", "Joystick": { "InstanceName": "INSTANCE", "VendorId": "0x0403", "ProductId": "0x6001" }, "Keys": [ KEYS ] }"""
                .Replace("INSTANCE", instanceName).Replace("KEYS", keys);

        private static JSchema LoadDeviceSchema()
            => CpFlightDeviceDescriptionLoader.LoadSchema(Path.Combine(TestDevices.DeviceFolder, CpFlightDeviceDescriptionLoader.SchemaFileName));

        private static CpFlightDeviceDescription Parse(string json, CpFlightModuleInfo module)
            => CpFlightDeviceDescriptionLoader.Parse(json, LoadDeviceSchema(), "device.efis.json", module);

        private static string ParseExpectingFailure(string json, CpFlightModuleInfo module)
            => Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => Parse(json, module)).Message;

        #region Placeholders

        [TestMethod]
        public void Parse_ShouldFillInThePlaceholders_WhenTheModuleGivesTheirValues()
        {
            // Act
            var device = Parse(EfisJson(), FirstOfficer);

            // Assert: outputs and displays are not needed for a module.
            CollectionAssert.AreEqual(new[] { "M011", "M012" }, device.Keys.Select(key => key.Command).ToArray());
            Assert.AreEqual("EFIS F/O", device.Label);
            Assert.AreEqual("CPFlight EFIS737 F/O", device.Joystick.InstanceName);
            Assert.IsEmpty(device.Outputs);
            Assert.IsEmpty(device.Displays);
        }

        [TestMethod]
        public void Parse_ShouldNameThePlaceholder_WhenItHasNoValue()
        {
            // Act
            var message = ParseExpectingFailure(EfisJson(), Module("EFI2", ("Name", "F/O")));

            // Assert
            StringAssert.Contains(message, "{Side}");
        }

        [TestMethod]
        public void Parse_ShouldNameThePlaceholder_WhenTheFileDoesNotUseIt()
        {
            // Act
            var message = ParseExpectingFailure(EfisJson(), Module("EFI2", ("Side", "1"), ("Name", "F/O"), ("Sied", "1")));

            // Assert
            StringAssert.Contains(message, "Sied");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAFileWithPlaceholdersIsReadAsAModel()
        {
            // Act
            var message = ParseExpectingFailure(EfisJson(), module: null);

            // Assert
            StringAssert.Contains(message, "{Side}");
        }

        #endregion

        #region Positions and names

        [TestMethod]
        public void Parse_ShouldLabelEveryPositionWithItsSelector_WhenTheFileHasPositions()
        {
            // Act
            var device = Parse(EfisJson(), FirstOfficer);

            // Assert
            CollectionAssert.AreEqual(new[] { "ND MODE APP", "ND MODE VOR" }, device.Keys.Select(key => key.ButtonLabel).ToArray());
            Assert.IsEmpty(device.SwitchGroups);
        }

        [TestMethod]
        [DataRow("""{ "Command": "M0{Side}1", "Button": 1, "Label": "APP", "Kind": "Position", "GroupLabel": "ND MODE" }""", "at least 2")]
        [DataRow("""{ "Command": "M0{Side}1", "Button": 1, "Label": "APP", "Kind": "Position" }""", "needs the GroupLabel")]
        [DataRow("""{ "Command": "M0{Side}1", "Label": "APP", "Kind": "Position", "GroupLabel": "ND MODE" }""", "needs a Button")]
        [DataRow(PositionKeys + """, { "Command": "K1", "Button": 3, "Label": "ON", "Kind": "SwitchOn", "GroupLabel": "ND MODE" }, { "Command": "K2", "Label": "OFF", "Kind": "SwitchOff", "GroupLabel": "ND MODE" }""", "by a switch and by a selector")]
        public void Parse_ShouldFail_WhenAPositionIsWrong(string keys, string expectedInMessage)
        {
            // Act
            var message = ParseExpectingFailure(EfisJson(keys), FirstOfficer);

            // Assert
            StringAssert.Contains(message, expectedInMessage);
        }

        [TestMethod]
        [DataRow("CPFlight OTHER {Name}", "must be 'CPFlight EFIS737'")]
        [DataRow("CPFlight EFIS737{Name}", "must be 'CPFlight EFIS737'")]
        [DataRow("CPFlight EFIS737 {Name}/ X", "separate a name from a serial")]
        public void Parse_ShouldFail_WhenTheNameOfTheModuleIsWrong(string instanceName, string expectedInMessage)
        {
            // Act
            var message = ParseExpectingFailure(EfisJson(instanceName: instanceName), FirstOfficer);

            // Assert
            StringAssert.Contains(message, expectedInMessage);
        }

        #endregion

        #region Module table

        private static void WithFolder(string modules, Action<string> test, string efisJson = null)
        {
            var folder = Directory.CreateTempSubdirectory("cpflight-modules-").FullName;
            try
            {
                foreach (var file in Directory.GetFiles(TestDevices.DeviceFolder, "*.json")) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));

                var configFile = Path.Combine(folder, CpFlightFamilyCatalog.FileName);
                var config = JObject.Parse(File.ReadAllText(configFile));
                config["Modules"] = JArray.Parse("[" + modules + "]");
                File.WriteAllText(configFile, config.ToString());
                if (efisJson is not null) File.WriteAllText(Path.Combine(folder, "device.efis.json"), efisJson);

                test(folder);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        private const string BothModules = """
            { "Id": "EFI2", "Device": "device.efis.json", "Placeholders": { "Side": "1", "Name": "F/O" } },
            { "Id": "EFI1", "Device": "device.efis.json", "Placeholders": { "Side": "0", "Name": "CAPT" } },
            { "Id": "NAV1" }
            """;

        [TestMethod]
        public void LoadFolder_ShouldReadOneFileForBothModules_WhenBothLinkIt()
        {
            WithFolder(BothModules, folder =>
            {
                // Act
                List<string> problems = [];
                var modules = CpFlightModuleDeviceCatalog.LoadFolder(folder, problems);

                // Assert
                Assert.IsEmpty(problems, string.Join(" ", problems));
                CollectionAssert.AreEqual(new[] { "EFI1", "EFI2" }, modules.Select(module => module.Module.Id).ToArray());
                CollectionAssert.AreEqual(new[] { "M001", "M011" }, modules.Select(module => module.Device.Keys[0].Command).ToArray());
            }, EfisJson());
        }

        [TestMethod]
        public void LoadFolder_ShouldNotOfferTheModuleFileAsAModel_WhenTheModuleTableLinksIt()
        {
            WithFolder(BothModules, folder =>
            {
                // Act
                List<string> problems = [];
                var models = CpFlightDeviceDescriptionLoader.LoadFolder(folder, problems);

                // Assert
                Assert.IsEmpty(problems, string.Join(" ", problems));
                Assert.DoesNotContain("EFIS737", models.Select(device => device.Model));
            }, EfisJson());
        }

        [TestMethod]
        public void LoadFolder_ShouldNameTheModuleAndTheFile_WhenTheFileIsMissing()
        {
            WithFolder(BothModules, folder =>
            {
                // Act
                List<string> problems = [];
                var modules = CpFlightModuleDeviceCatalog.LoadFolder(folder, problems);

                // Assert
                Assert.IsEmpty(modules);
                Assert.HasCount(2, problems);
                StringAssert.Contains(problems[0], "EFI1");
                StringAssert.Contains(problems[0], "device.efis.json");
            });
        }

        [TestMethod]
        public void LoadFolder_ShouldRefuseTheSecondModule_WhenBothGetTheSameName()
        {
            WithFolder(BothModules, folder =>
            {
                // Act
                List<string> problems = [];
                var modules = CpFlightModuleDeviceCatalog.LoadFolder(folder, problems);

                // Assert
                Assert.AreEqual("EFI1", modules.Single().Module.Id);
                StringAssert.Contains(problems.Single(), "already used by module EFI1");
            }, EfisJson(instanceName: "CPFlight EFIS737"));
        }

        [TestMethod]
        [DataRow("""{ "Id": "EFI1", "Placeholders": { "Side": "0" } }""", "no Device")]
        [DataRow("""{ "Id": "EFI1", "Device": "device.mcp737el.json" }""", "already belongs to a model")]
        [DataRow("""{ "Id": "EFI1", "Device": "device.efis.json", "Placeholders": { "Side": 0 } }""", "Side")]
        public void LoadConfigFolder_ShouldReportTheModule_WhenItsEntryIsWrong(string module, string expectedInProblem)
        {
            WithFolder(module, folder =>
            {
                // Act
                List<string> problems = [];
                CpFlightFamilyCatalog.LoadConfigFolder(folder, problems);

                // Assert
                StringAssert.Contains(string.Join(" ", problems), expectedInProblem);
            });
        }

        [TestMethod]
        public void LoadFolder_ShouldReportNoProblems_WhenTheShippedFilesAreRead()
        {
            // Act
            List<string> problems = [];
            CpFlightModuleDeviceCatalog.LoadFolder(TestDevices.DeviceFolder, problems);

            // Assert
            Assert.IsEmpty(problems, string.Join(" ", problems));
        }

        #endregion

        #region Session

        private static readonly CpFlightKeyInfo Position = new("S001", "10", CpFlightKeyKind.Position, 19, "ND RANGE");

        [TestMethod]
        public void Poll_ShouldReportTheModulesBeforeTheFirstPosition_WhenThePanelStarts()
        {
            // Arrange
            var port = new ScriptedCpFlightTransport();
            var clock = new FakeClock();
            var session = new CpFlightSession(port, clock.Read, device: TestDevices.Mcp737el(), findModuleKey: command => command == Position.Command ? Position : null);
            List<string> order = [];
            session.ModulesReported += (sender, e) => order.Add("modules " + string.Join(" ", session.Info.ModuleList.ActiveModules.Select(module => module.Id)));
            session.KeyReceived += (sender, e) => order.Add(e.Command);
            session.StateDump += (sender, e) => order.Add("dump " + string.Join(" ", e.SwitchCommands.Order()));
            session.Start();

            // Act: the position of the module comes 400 ms after the first switch and 400 ms before the second one, so the
            // dump would end in between if the module did not count.
            foreach (var (wait, message) in new[] { (35, "KCPF"), (15, "CPMCP737EL117"), (5500, "CHIAVE0000000"), (50, "MOD485EFI1"), (1960, "K038"), (400, "S001"), (400, "K041"), (600, null) })
            {
                clock.AdvanceMs(wait);
                if (message is not null) port.Receive(message);
                session.Poll();
            }

            // Assert
            CollectionAssert.AreEqual(new[] { "modules EFI1", "S001", "dump K038 K041" }, order);
        }

        #endregion
    }
}
