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
        [DataRow("""{ "Command": "M0{Side}1", "ReleaseCommand": "M0{Side}2", "Button": 1, "Label": "APP", "Kind": "Position", "GroupLabel": "ND MODE" }""", "cannot have a ReleaseCommand")]
        [DataRow("""{ "Command": "B0{Side}1", "ReleaseCommand": "B0{Side}1", "Button": 1, "Label": "WXR", "Kind": "Momentary" }""", "Duplicate key command")]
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

        #region Position knobs

        [TestMethod]
        [DataRow("WXR_AN010530", "TILT L")]
        [DataRow("WXR_AN040000", "GAIN R")]
        [DataRow("WXR_AN01", null)]
        [DataRow("WXR_AN01+530", null)]
        [DataRow("WXR_AN050530", null)]
        [DataRow("WXR_KEYP01", null)]
        public void FindPositionKnob_ShouldFindTheKnob_WhenItsCommandIsFollowedByDigits(string message, string expectedLabel)
        {
            // Act / Assert
            Assert.AreEqual(expectedLabel, Shipped("WXR2").FindPositionKnob(message)?.Label);
        }

        [TestMethod]
        [DataRow(""", "Kind": "Position", "OffAbove": 700""", "belong together")]
        [DataRow(""", "Kind": "Position", "OnButton": 3""", "belong together")]
        [DataRow(""", "Kind": "Position", "OffAbove": 700, "OnButton": 1""", "Duplicate button number")]
        public void Parse_ShouldFail_WhenTheOffLimitOrTheOnButtonIsWrong(string fields, string expectedInMessage)
        {
            // Arrange
            var json = EncoderJson(fields).Replace("\"V10\"", "\"ASP1AN01\"");

            // Act
            var failure = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => Parse(json, FirstOfficer));

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), expectedInMessage);
        }

        [TestMethod]
        [DataRow("ILS 109.50", "E0FRQ01AILS 109.50")]
        [DataRow(" VOR ___.__ ", "E0FRQ01AVOR ___.__")]
        [DataRow("GLS 8545_", "E0FRQ01AGLS 8545_")]
        [DataRow("109.50", null)]
        [DataRow("ILS 109.505", null)]
        [DataRow("ILS 109.50\nK999", null)]
        [DataRow("", null)]
        public void TryFormat_ShouldOnlySendATextThatFits_WhenTheWindowIsATextWindow(string text, string expectedCommand)
        {
            // Act
            CpFlightMcp737DisplayFormatter.TryFormat(Shipped("M_NAV1").FindDisplayById("LCD ACTIVE"), text, out var command);

            // Assert
            Assert.AreEqual(expectedCommand, command);
        }

        [TestMethod]
        [DataRow("-12.4", "E02EC04-012")]
        [DataRow("0", "E02EC04+000")]
        [DataRow("250", "E02EC04+100")]
        public void TryFormat_ShouldSendPercentWithASign_WhenTheWindowShowsTheTrim(string value, string expectedCommand)
        {
            // Act
            CpFlightMcp737DisplayFormatter.TryFormat(Shipped("TRIM").FindDisplayById("LCD TRIM"), value, out var command);

            // Assert
            Assert.AreEqual(expectedCommand, command);
        }

        [TestMethod]
        [DataRow(""" "Displays": [ { "Command": "E0FRQ01A", "Id": "A", "Label": "A", "Format": { "Kind": "Text", "Pattern": "(ILS", "Length": 10 } } ]""", "is not a regular expression")]
        [DataRow(""" "Values": [ { "Id": "A", "Label": "A", "Commands": [ "HF1A" ], "Kind": "NavFrequency", "AxisId": 48 } ]""", "offset commands")]
        [DataRow(""" "Values": [ { "Id": "A", "Label": "A", "Commands": [ "E003502" ], "Kind": "PlainNumber", "AxisId": 48 } ]""", "offset commands")]
        [DataRow(""" "Values": [ { "Id": "A", "Label": "A", "Commands": [ "HF1A" ], "Kind": "PlainNumber", "AxisId": 48, "Writable": true, "Min": 0, "Max": 9 } ]""", "cannot be Writable")]
        [DataRow(""" "Values": [ { "Id": "A", "Label": "A", "Commands": [ "HF1A" ], "Kind": "PlainNumber", "AxisId": 48 }, { "Id": "B", "Label": "B", "Commands": [ "HF1A" ], "Kind": "PlainNumber", "AxisId": 49 } ]""", "Duplicate encoder command")]
        public void Parse_ShouldFail_WhenATextWindowOrAPlainNumberIsWrong(string section, string expectedInMessage)
        {
            // Act
            var message = ParseExpectingFailure($$"""{ "Model": "EFIS737", "Label": "EFIS {Name} {Side}", "Keys": [ { "Command": "B001", "Button": 1, "Label": "WXR", "Kind": "Momentary" } ],{{section}} }""", FirstOfficer);

            // Assert
            StringAssert.Contains(message, expectedInMessage);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAModuleHasNoKeysAndNoEncoders()
        {
            // Act
            var message = ParseExpectingFailure("""{ "Model": "EFIS737", "Label": "EFIS {Name} {Side}", "Keys": [] }""", FirstOfficer);

            // Assert
            StringAssert.Contains(message, "Keys is empty");
        }

        [TestMethod]
        [DataRow("V10", "Position")]
        [DataRow("WXR_AN01", "Absolute")]
        public void Parse_ShouldFail_WhenTheKindDoesNotFitTheCommand(string command, string kind)
        {
            // Arrange
            var json = EncoderJson($", \"Kind\": \"{kind}\"").Replace("\"Command\": \"V10\"", $"\"Command\": \"{command}\"");

            // Act
            var failure = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => Parse(json, FirstOfficer));

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), $"Encoder {command} ('MINS') is {kind}.");
        }

        #endregion

        #region Relative encoders

        private static string EncoderJson(string encoder, string displays = "")
            => EfisJson().Replace("\"Keys\"", $"\"Encoders\": [ {{ \"Command\": \"V10\", \"Label\": \"MINS\", \"AxisId\": 48{encoder} }} ], \"Displays\": [ {displays} ], \"Keys\"");

        [TestMethod]
        public void Parse_ShouldReadTheTwoButtons_WhenTheEncoderIsRelative()
        {
            // Act
            var encoder = Parse(EncoderJson(""", "Kind": "Relative", "DecreaseButton": 3, "IncreaseButton": 4"""), FirstOfficer).Encoders.Single();

            // Assert
            Assert.AreEqual(CpFlightEncoderKind.Relative, encoder.Kind);
            Assert.AreEqual((3, "MINS DEC"), (encoder.DecreaseButton.Value, encoder.DecreaseLabel));
            Assert.AreEqual((4, "MINS INC"), (encoder.IncreaseButton.Value, encoder.IncreaseLabel));
        }

        [TestMethod]
        [DataRow(""", "Kind": "Relative", "DecreaseButton": 3""", "", "needs a DecreaseButton and an IncreaseButton")]
        [DataRow(""", "DecreaseButton": 3, "IncreaseButton": 4""", "", "is Absolute, so it cannot have")]
        [DataRow(""", "Kind": "Relative", "DecreaseButton": 1, "IncreaseButton": 4""", "", "Duplicate button number 1")]
        [DataRow(""", "Kind": "Relative", "DecreaseButton": 3, "IncreaseButton": 4""", """{ "Command": "V10", "Id": "LCD", "Label": "LCD", "Format": { "Kind": "Degrees" } }""", "no display can have the same Command")]
        public void Parse_ShouldFail_WhenTheEncoderIsWrong(string encoder, string displays, string expectedInMessage)
        {
            // Act
            var message = ParseExpectingFailure(EncoderJson(encoder, displays), FirstOfficer);

            // Assert
            StringAssert.Contains(message, expectedInMessage);
        }

        [TestMethod]
        [DataRow("1010", true, 10)]
        [DataRow("0002", true, -2)]
        [DataRow(" 1999", true, 999)]
        [DataRow("1000", false, 0)]
        [DataRow("2001", false, 0)]
        [DataRow("090", false, 0)]
        [DataRow("+010", false, 0)]
        [DataRow(null, false, 0)]
        public void TryParseRelativeStep_ShouldReadDirectionAndStep_WhenTheTextHasBoth(string payload, bool expected, int expectedStep)
        {
            // Act
            var result = CpFlightMcp737Protocol.TryParseRelativeStep(payload, out int step);

            // Assert
            Assert.AreEqual(expected, result);
            Assert.AreEqual(expectedStep, step);
        }

        #endregion

        #region Shipped module files

        // The shipped file, read once for each module that links it.
        private static readonly Lazy<List<CpFlightModuleDevice>> shippedModules = new(() =>
        {
            List<string> problems = [];
            var modules = CpFlightModuleDeviceCatalog.LoadFolder(TestDevices.DeviceFolder, problems);
            Assert.IsEmpty(problems, string.Join(" ", problems));
            return modules;
        });

        private static CpFlightDeviceDescription Shipped(string moduleId) => shippedModules.Value.Single(module => module.Id == moduleId).Device;

        [TestMethod]
        [DataRow("EFI1", "CPFlight EFIS737 CAPT", "B001 M005 S008 K070 K063 V10 V11")]
        [DataRow("EFI2", "CPFlight EFIS737 F/O", "B011 M015 S018 K170 K163 V12 V13")]
        public void ShippedEfis_ShouldHaveTheCommandsOfItsSide_WhenTheModuleIsLoaded(string moduleId, string expectedName, string expectedCommands)
        {
            // Act
            var device = Shipped(moduleId);
            var commands = device.Keys.Select(key => key.Command).Concat(device.Encoders.Select(encoder => encoder.Command)).ToList();

            // Assert
            Assert.AreEqual(expectedName, device.Joystick.InstanceName);
            CollectionAssert.IsSubsetOf(expectedCommands.Split(' '), commands);
        }

        [TestMethod]
        public void ShippedEfis_ShouldShareOnlyTheFourCommonButtons_WhenBothSidesAreCompared()
        {
            // Act
            var shared = Shipped("EFI1").Keys.Select(key => key.Command).Intersect(Shipped("EFI2").Keys.Select(key => key.Command)).ToArray();

            // Assert
            CollectionAssert.AreEquivalent(new[] { "K044", "K045", "K048", "K049" }, shared);
            Assert.IsEmpty(Shipped("EFI1").Encoders.Select(encoder => encoder.Command).Intersect(Shipped("EFI2").Encoders.Select(encoder => encoder.Command)));
        }

        [TestMethod]
        public void ShippedAudioPanel_ShouldBeTwoControllersWithAllKnobs_WhenTheModuleIsLoaded()
        {
            // Act
            var parts = shippedModules.Value.Where(module => module.Module.Id == "ASP2").ToList();

            // Assert
            CollectionAssert.AreEqual(new[] { "ASP2", "ASP2-2" }, parts.Select(part => part.Id).ToArray());
            CollectionAssert.AreEqual(new[] { "CPFlight ASP737 ASP2", "CPFlight ASP737 ASP2 NAV" }, parts.Select(part => part.Device.Joystick.InstanceName).ToArray());
            CollectionAssert.AreEqual(Enumerable.Range(1, 14).Select(number => $"ASP2AN{number:00}").ToArray(),
                parts.SelectMany(part => part.Device.Encoders).Select(knob => knob.Command).ToArray());
        }

        [TestMethod]
        public void ShippedModules_ShouldNotBeDetectedByMessage_WhenAMultiRadioSendsTheSame()
        {
            // Act
            var switchedOff = shippedModules.Value.Where(module => !module.Module.DetectByMessage).Select(module => module.Module.Id).ToArray();

            // Assert
            CollectionAssert.AreEqual(new[] { "COM1", "COM2" }, switchedOff);
        }

        [TestMethod]
        public void ShippedEfis_ShouldNotUseACommandOfThePanel_WhenComparedWithTheMcp()
        {
            // Act
            var panelCommands = TestDevices.Mcp737el().Keys.Select(key => key.Command).ToList();

            // Assert
            Assert.IsEmpty(shippedModules.Value.SelectMany(module => module.Device.Keys).Select(key => key.Command).Intersect(panelCommands));
        }

        [TestMethod]
        [DataRow("EFI1", "efis737")]
        [DataRow("NAV1", "nav737")]
        [DataRow("COM1", "com737")]
        [DataRow("ADF1", "adf737")]
        [DataRow("XPND", "atc737")]
        [DataRow("WXR2", "wxr737")]
        [DataRow("ASP1", "asp737")]
        [DataRow("ASP1-2", "aspnav737")]
        [DataRow("RADAR", "radar737")]
        [DataRow("CDU1", "cdu737")]
        [DataRow("MIP1", "mip737")]
        [DataRow("FIRE", "fire737")]
        [DataRow("CARGO", "cargo737")]
        [DataRow("M_VHF1", "multi737")]
        [DataRow("M_VHF1-2", "multihf737")]
        [DataRow("M_NAV1", "mmnav737")]
        [DataRow("TRIM", "trim737")]
        public void ToMarkdown_ShouldMatchTheCheckedInPage_WhenTheModuleFileIsUnchanged(string moduleId, string pageName)
        {
            // Arrange
            var checkedInPage = File.ReadAllText(Path.Combine(TestDevices.RepositoryRoot, "docs", "cpflight", pageName + ".md")).Replace("\r\n", "\n");

            // Act
            var generatedPage = CpFlightDeviceDocumentation.ToMarkdown(Shipped(moduleId));

            // Assert
            Assert.AreEqual(checkedInPage, generatedPage, $"docs/cpflight/{pageName}.md is out of date. Replace it with the text CpFlightDeviceDocumentation.ToMarkdown produces for module {moduleId}.");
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

                // The test's own module file takes the place of the shipped ones, or there is none.
                foreach (var moduleFile in shippedModules.Value.SelectMany(module => module.Module.MoreDevices.Append(module.Module.Device)).Distinct()) File.Delete(Path.Combine(folder, moduleFile));
                // A model that takes its keys from one of those files cannot be read without it.
                foreach (var modelFile in Directory.GetFiles(folder, CpFlightDeviceDescriptionLoader.FilePattern).Where(file => JObject.Parse(File.ReadAllText(file))["KeysFrom"] is not null)) File.Delete(modelFile);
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
        [DataRow("""{ "Id": "EFI1", "DetectByMessage": false }""", "has DetectByMessage but no Device")]
        [DataRow("""{ "Id": "ASP1", "MoreDevices": [ "device.aspnav.json" ] }""", "has MoreDevices but no Device")]
        [DataRow("""{ "Id": "ASP1", "Device": "device.asp.json", "MoreDevices": [ "device.mcp737el.json" ] }""", "already belongs to a model")]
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
