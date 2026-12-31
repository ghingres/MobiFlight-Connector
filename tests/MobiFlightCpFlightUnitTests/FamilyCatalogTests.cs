using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests;
using Newtonsoft.Json.Schema;

namespace MobiFlightCpFlight.Protocol.Tests
{
    /// <summary>Tests the CPFlight configuration file (cpflight.config.json): its families, its links to the device files, its module table, its rules and its match with the device files.</summary>
    [TestClass]
    public class FamilyCatalogTests
    {
        private const string SourceName = "test-families.json";

        private static JSchema LoadShippedSchema()
            => JSchema.Parse(File.ReadAllText(Path.Combine(TestDevices.DeviceFolder, CpFlightFamilyCatalog.SchemaFileName)));

        private static List<CpFlightFamilyInfo> LoadShippedCatalog()
        {
            List<string> problems = [];
            var families = CpFlightFamilyCatalog.LoadFolder(TestDevices.DeviceFolder, problems);
            Assert.IsEmpty(problems, string.Join(" ", problems));
            return families;
        }

        private static CpFlightDeviceDescriptionException ParseExpectingFailure(string json)
            => Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => CpFlightFamilyCatalog.Parse(json, LoadShippedSchema(), SourceName));

        /// <summary>A catalogue with one family and the given model entries (the text between the brackets of Models).</summary>
        private static string CatalogJson(string models, string familyId = "MCP", string protocol = "mcp-ascii")
            => $$"""{ "Families": [ { "Id": "{{familyId}}", "Label": "Test family", "Protocol": "{{protocol}}", "Models": [ {{models}} ] } ] }""";

        #region Shipped catalogue

        [TestMethod]
        public void LoadFolder_ShouldLoadTheShippedCatalogWithoutProblems_WhenTheFileIsShipped()
        {
            // Act
            var families = LoadShippedCatalog();

            // Assert
            Assert.IsNotEmpty(families);
        }

        [TestMethod]
        public void ShippedCatalog_ShouldListEveryDeviceFile_WhenCompared()
        {
            // Arrange
            var listedModels = LoadShippedCatalog().SelectMany(family => family.Models).Select(entry => entry.Model).ToList();

            // Act
            List<string> problems = [];
            var deviceModels = CpFlightDeviceDescriptionLoader.LoadFolder(TestDevices.DeviceFolder, problems).Select(device => device.Model).Distinct().ToList();

            // Assert: a device file that the catalogue forgets would show up in the dialog without a family.
            CollectionAssert.AreEquivalent(deviceModels, listedModels);
        }

        [TestMethod]
        public void ShippedCatalog_ShouldOfferTcpDefaultsOnlyForModelsWithATcpConnection_WhenComparedToTheDeviceFiles()
        {
            // Arrange
            var entries = LoadShippedCatalog().SelectMany(family => family.Models).ToList();

            // Act / Assert
            foreach (var entry in entries)
            {
                var supportsTcp = TestDevices.Load(entry.Model).Connections.Contains(CpFlightEndpointType.Tcp);
                Assert.AreEqual(supportsTcp, entry.TcpDefaults is not null, $"{entry.Model}: TcpDefaults must be present exactly when the device file allows Tcp.");
            }
        }

        [TestMethod]
        public void ShippedCatalog_ShouldGiveTheProItsQuickStartAddress_WhenRead()
        {
            // Act
            var pro = LoadShippedCatalog().SelectMany(family => family.Models).Single(entry => entry.Model == "MCP737PRO");

            // Assert
            Assert.AreEqual("192.168.1.40", pro.TcpDefaults.Host);
            Assert.AreEqual(4500, pro.TcpDefaults.Port);
            Assert.AreEqual(38400, pro.BaudRate);
        }

        [TestMethod]
        public void ShippedCatalog_ShouldUseAProtocolTheProgramKnows_WhenRead()
        {
            // Act
            var protocols = LoadShippedCatalog().Select(family => family.Protocol).Distinct().ToList();

            // Assert
            CollectionAssert.AreEquivalent(new[] { CpFlightFamilyInfo.McpAsciiProtocol, CpFlightFamilyInfo.CduAsciiProtocol }, protocols);
        }

        #endregion

        #region Device links and module table

        private static CpFlightConfig LoadShippedConfig()
        {
            List<string> problems = [];
            var config = CpFlightFamilyCatalog.LoadConfigFolder(TestDevices.DeviceFolder, problems);
            Assert.IsEmpty(problems, string.Join(" ", problems));
            return config;
        }

        /// <summary>A configuration with one model and the given module entries (the text between the brackets of Modules).</summary>
        private static string ConfigJson(string modules, string modelExtra = "")
            => $$"""{ "Families": [ { "Id": "MCP", "Label": "Test family", "Protocol": "mcp-ascii", "Models": [ { "Model": "ONE"{{modelExtra}} } ] } ], "Modules": [ {{modules}} ] }""";

        [TestMethod]
        public void ShippedConfig_ShouldLinkEveryModelToAnExistingDeviceFileOfThatModel_WhenCompared()
        {
            // Arrange
            var entries = LoadShippedConfig().Families.SelectMany(family => family.Models).ToList();

            // Act / Assert
            foreach (var entry in entries)
            {
                Assert.IsFalse(string.IsNullOrEmpty(entry.Device), $"{entry.Model}: the configuration names no device file.");

                var deviceFile = Directory.GetFiles(TestDevices.DeviceFolder, entry.Device, SearchOption.AllDirectories).SingleOrDefault();
                Assert.IsNotNull(deviceFile, $"{entry.Model}: the device file {entry.Device} does not exist.");
                StringAssert.Contains(File.ReadAllText(deviceFile), $"\"Model\": \"{entry.Model}\"", $"{entry.Device} does not describe {entry.Model}.");
            }
        }

        [TestMethod]
        public void ShippedConfig_ShouldKnowTheTwentyFiveModuleIdsOfTheTestSetup_WhenRead()
        {
            // Arrange
            // Act
            var modules = LoadShippedConfig().Modules;

            // Assert
            Assert.HasCount(25, modules);
            Assert.HasCount(25, modules.Select(module => module.Id).Distinct(StringComparer.Ordinal).ToList());
            Assert.IsTrue(modules.Any(module => module.Id == "M_NAV1"));
            Assert.IsTrue(modules.All(module => !string.IsNullOrEmpty(module.Description)), "Every module id has a description.");
        }

        [TestMethod]
        public void ShippedConfig_ShouldLinkModulesOnlyToExistingDeviceFiles_WhenTheyNameOne()
        {
            // Arrange
            var linked = LoadShippedConfig().Modules.Where(module => !string.IsNullOrEmpty(module.Device)).ToList();

            // Act / Assert
            foreach (var module in linked)
            {
                var found = Directory.GetFiles(TestDevices.DeviceFolder, module.Device, SearchOption.AllDirectories).Length;
                Assert.AreEqual(1, found, $"{module.Id}: the device file {module.Device} does not exist.");
            }
        }

        [TestMethod]
        [DataRow("", "ONE")]
        [DataRow("\"DefaultModel\": \"TWO\", ", "TWO")]
        public void ParseConfig_ShouldGiveTheDefaultModelOrTheFirstOne_WhenTheTextIsValid(string defaultEntry, string expected)
        {
            // Arrange
            var json = ConfigJson(string.Empty, """ }, { "Model": "TWO" """).Replace("{ \"Families\"", "{ " + defaultEntry + "\"Families\"");

            // Act
            var config = CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName);

            // Assert
            Assert.AreEqual(expected, config.DefaultModel);
        }

        [TestMethod]
        [DataRow("", 3, 2)]
        [DataRow("\"Checklist\": { \"KnobClicks\": 5 }, ", 5, 2)]
        [DataRow("\"Checklist\": { \"KnobClicks\": 5, \"HoldSeconds\": 4 }, ", 5, 4)]
        public void ParseConfig_ShouldGiveTheChecklistNumbersOrTheirDefaults_WhenTheTextIsValid(string checklistEntry, int knobClicks, int holdSeconds)
        {
            // Arrange
            var json = ConfigJson(string.Empty).Replace("{ \"Families\"", "{ " + checklistEntry + "\"Families\"");

            // Act
            var config = CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName);

            // Assert
            Assert.AreEqual((knobClicks, holdSeconds), (config.Checklist.KnobClicks, config.Checklist.HoldSeconds));
        }

        [TestMethod]
        public void ParseConfig_ShouldFail_WhenAChecklistNumberIsOutOfRange()
        {
            // Arrange
            var json = ConfigJson(string.Empty).Replace("{ \"Families\"", "{ \"Checklist\": { \"KnobClicks\": 0 }, \"Families\"");

            // Act and assert
            Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName));
        }

        [TestMethod]
        public void ParseConfig_ShouldFail_WhenNoFamilyListsTheDefaultModel()
        {
            // Arrange
            var json = ConfigJson(string.Empty).Replace("{ \"Families\"", "{ \"DefaultModel\": \"NONE\", \"Families\"");

            // Act
            var exception = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(
                () => CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName));

            // Assert
            StringAssert.Contains(exception.Message, "DefaultModel is 'NONE'");
        }

        [TestMethod]
        public void ShippedConfig_ShouldStillStartWithTheEl_WhenRead()
        {
            // Arrange
            // Act
            var config = LoadShippedConfig();

            // Assert
            Assert.AreEqual(CpFlightMcp737Models.El, config.DefaultModel);
        }

        [TestMethod]
        public void ParseConfig_ShouldReadModulesAndDeviceLinks_WhenTheTextIsValid()
        {
            // Arrange
            var json = ConfigJson(
                """{ "Id": "EFI1", "Description": "EFIS 1", "Device": "device.efis.json" }, { "Id": "M_NAV1" }""",
                """, "Device": "device.one.json" """);

            // Act
            var config = CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName);

            // Assert
            Assert.AreEqual("device.one.json", config.Families.Single().Models.Single().Device);
            Assert.HasCount(2, config.Modules);
            Assert.AreEqual("EFIS 1", config.Modules[0].Description);
            Assert.AreEqual("device.efis.json", config.Modules[0].Device);
            Assert.AreEqual(string.Empty, config.Modules[1].Device);
            Assert.AreEqual(CpFlightModuleVariant.Upgraded, config.Modules[1].Variant);
        }

        [TestMethod]
        public void ParseConfig_ShouldGiveNoModules_WhenTheModulesSectionIsMissing()
        {
            // Arrange
            var json = CatalogJson("""{ "Model": "ONE" }""");

            // Act
            var config = CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName);

            // Assert
            Assert.IsEmpty(config.Modules);
            Assert.HasCount(1, config.Families);
        }

        [TestMethod]
        public void ParseConfig_ShouldReportDuplicateModuleIds_WhenAnIdIsListedTwice()
        {
            // Arrange
            var json = ConfigJson("""{ "Id": "EFI1" }, { "Id": "EFI1" }""");

            // Act
            var exception = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(
                () => CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName));

            // Assert
            StringAssert.Contains(string.Join(" ", exception.Problems), "Module id EFI1 is listed 2 times");
        }

        [TestMethod]
        public void ParseConfig_ShouldReportDuplicateDeviceLinks_WhenTwoModelsShareAFile()
        {
            // Arrange
            var json = """{ "Families": [ { "Id": "MCP", "Label": "T", "Protocol": "mcp-ascii", "Models": [ { "Model": "ONE", "Device": "device.a.json" }, { "Model": "TWO", "Device": "device.A.json" } ] } ] }""";

            // Act
            var exception = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(
                () => CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName));

            // Assert
            StringAssert.Contains(string.Join(" ", exception.Problems), "is linked from 2 models");
        }

        [TestMethod]
        [DataRow("""{ "Id": "EFI1", "Device": "efis.json" }""")]
        [DataRow("""{ "Id": "EFI 1" }""")]
        [DataRow("""{ "Id": "" }""")]
        [DataRow("""{ "Description": "no id" }""")]
        [DataRow("""{ "Id": "EFI1", "Unknown": 1 }""")]
        public void ParseConfig_ShouldRejectTheEntry_WhenAModuleBreaksTheSchema(string module)
        {
            // Arrange
            var json = ConfigJson(module);

            // Act
            var exception = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(
                () => CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName));

            // Assert
            Assert.IsNotEmpty(exception.Problems);
        }

        [TestMethod]
        public void ParseConfig_ShouldRejectADeviceLinkThatIsNotADeviceFileName_WhenTheNameIsWrong()
        {
            // Arrange
            var json = ConfigJson(string.Empty, """, "Device": "mcp737el.cpflight.json" """);

            // Act
            var exception = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(
                () => CpFlightFamilyCatalog.ParseConfig(json, LoadShippedSchema(), SourceName));

            // Assert
            Assert.IsNotEmpty(exception.Problems);
        }

        [TestMethod]
        public void LoadConfigFolder_ShouldGiveAnEmptyConfigAndAProblem_WhenTheFolderDoesNotExist()
        {
            // Arrange
            List<string> problems = [];

            // Act
            var config = CpFlightFamilyCatalog.LoadConfigFolder(Path.Combine(Path.GetTempPath(), "cpflight-missing-" + Guid.NewGuid()), problems);

            // Assert
            Assert.IsEmpty(config.Families);
            Assert.IsEmpty(config.Modules);
            Assert.HasCount(1, problems);
        }

        #endregion

        #region Parse

        [TestMethod]
        public void Parse_ShouldReadFamiliesModelsAndDefaults_WhenTheTextIsValid()
        {
            // Arrange
            var json = CatalogJson("""{ "Model": "ONE", "BaudRate": 9600 }, { "Model": "TWO", "TcpDefaults": { "Host": "10.0.0.5", "Port": 4501 }, "Description": "note" }""");

            // Act
            var family = CpFlightFamilyCatalog.Parse(json, LoadShippedSchema(), SourceName).Single();

            // Assert
            Assert.AreEqual("MCP", family.Id);
            Assert.AreEqual("Test family", family.Label);
            Assert.AreEqual(9600, family.Models[0].BaudRate);
            Assert.IsNull(family.Models[0].TcpDefaults);
            Assert.AreEqual("10.0.0.5", family.Models[1].TcpDefaults.Host);
            Assert.AreEqual(4501, family.Models[1].TcpDefaults.Port);
            Assert.AreEqual("note", family.Models[1].Description);
        }

        [TestMethod]
        public void Parse_ShouldUseTheDefaultBaudRate_WhenTheModelHasNone()
        {
            // Act
            var family = CpFlightFamilyCatalog.Parse(CatalogJson("""{ "Model": "ONE" }"""), LoadShippedSchema(), SourceName).Single();

            // Assert
            Assert.AreEqual(CpFlightFamilyModel.DefaultBaudRate, family.Models[0].BaudRate);
        }

        [TestMethod]
        public void Parse_ShouldLeaveTheHostEmpty_WhenTheDeviceUsesDhcp()
        {
            // Act
            var family = CpFlightFamilyCatalog.Parse(CatalogJson("""{ "Model": "ONE", "TcpDefaults": { "Port": 6000 } }"""), LoadShippedSchema(), SourceName).Single();

            // Assert
            Assert.AreEqual(string.Empty, family.Models[0].TcpDefaults.Host);
            Assert.AreEqual(6000, family.Models[0].TcpDefaults.Port);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTheTextIsNotJson()
        {
            // Act
            var failure = ParseExpectingFailure("{ not json");

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "not valid JSON");
        }

        [TestMethod]
        [DataRow("""{ "Families": [] }""")]
        [DataRow("""{ }""")]
        [DataRow("""{ "Families": [ { "Id": "MCP", "Label": "L", "Protocol": "mcp-ascii", "Models": [] } ] }""")]
        [DataRow("""{ "Families": [ { "Id": "bad id", "Label": "L", "Protocol": "mcp-ascii", "Models": [ { "Model": "ONE" } ] } ] }""")]
        [DataRow("""{ "Families": [ { "Id": "MCP", "Label": "L", "Protocol": "mcp-ascii", "Models": [ { "Model": "ONE", "Extra": 1 } ] } ] }""")]
        [DataRow("""{ "Families": [ { "Id": "MCP", "Label": "L", "Protocol": "mcp-ascii", "Models": [ { "Model": "ONE", "BaudRate": 5 } ] } ] }""")]
        [DataRow("""{ "Families": [ { "Id": "MCP", "Label": "L", "Protocol": "mcp-ascii", "Models": [ { "Model": "ONE", "TcpDefaults": { "Port": 70000 } } ] } ] }""")]
        public void Parse_ShouldFail_WhenTheShapeBreaksTheSchema(string json)
        {
            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTheProtocolIsUnknown()
        {
            // Act
            var failure = ParseExpectingFailure(CatalogJson("""{ "Model": "ONE" }""", protocol: "telepathy"));

            // Assert: the schema lists the known protocols, so an unknown one is refused before the C# rules run.
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAFamilyIdIsUsedTwice()
        {
            // Arrange
            var json = """
                { "Families": [
                  { "Id": "MCP", "Label": "A", "Protocol": "mcp-ascii", "Models": [ { "Model": "ONE" } ] },
                  { "Id": "MCP", "Label": "B", "Protocol": "mcp-ascii", "Models": [ { "Model": "TWO" } ] } ] }
                """;

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "Duplicate family id MCP");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAModelIsListedTwice()
        {
            // Arrange
            var json = """
                { "Families": [
                  { "Id": "MCP", "Label": "A", "Protocol": "mcp-ascii", "Models": [ { "Model": "ONE" } ] },
                  { "Id": "OTHER", "Label": "B", "Protocol": "mcp-ascii", "Models": [ { "Model": "ONE" } ] } ] }
                """;

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "Model ONE is listed 2 times");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTcpDefaultsHaveNoPort()
        {
            // Act
            var failure = ParseExpectingFailure(CatalogJson("""{ "Model": "ONE", "TcpDefaults": { "Host": "10.0.0.5" } }"""));

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "Model ONE has TcpDefaults without a Port");
        }

        #endregion

        #region LoadFolder and the shared catalog

        [TestMethod]
        public void LoadFolder_ShouldReportAndReturnNothing_WhenTheFolderDoesNotExist()
        {
            // Arrange
            List<string> problems = [];

            // Act
            var families = CpFlightFamilyCatalog.LoadFolder(Path.Combine(Path.GetTempPath(), "cpflight-missing-" + Guid.NewGuid()), problems);

            // Assert
            Assert.IsEmpty(families);
            Assert.HasCount(1, problems);
        }

        [TestMethod]
        public void LoadFolder_ShouldReportAndReturnNothing_WhenTheCatalogFileIsMissing()
        {
            // Arrange
            var folder = Directory.CreateTempSubdirectory("cpflight-nofile-").FullName;
            try
            {
                List<string> problems = [];

                // Act
                var families = CpFlightFamilyCatalog.LoadFolder(folder, problems);

                // Assert
                Assert.IsEmpty(families);
                StringAssert.Contains(string.Join(" ", problems), CpFlightFamilyCatalog.FileName);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [TestMethod]
        public void LoadFolder_ShouldReportAndReturnNothing_WhenTheSchemaFileIsMissing()
        {
            // Arrange
            var folder = Directory.CreateTempSubdirectory("cpflight-noschema-").FullName;
            try
            {
                File.WriteAllText(Path.Combine(folder, CpFlightFamilyCatalog.FileName), CatalogJson("""{ "Model": "ONE" }"""));
                List<string> problems = [];

                // Act
                var families = CpFlightFamilyCatalog.LoadFolder(folder, problems);

                // Assert
                Assert.IsEmpty(families);
                StringAssert.Contains(string.Join(" ", problems), CpFlightFamilyCatalog.SchemaFileName);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [TestMethod]
        public void LoadFolder_ShouldPrefixTheProblemsWithTheFile_WhenTheCatalogIsBroken()
        {
            // Arrange
            var folder = Directory.CreateTempSubdirectory("cpflight-broken-").FullName;
            try
            {
                File.Copy(Path.Combine(TestDevices.DeviceFolder, CpFlightFamilyCatalog.SchemaFileName), Path.Combine(folder, CpFlightFamilyCatalog.SchemaFileName));
                var catalogFile = Path.Combine(folder, CpFlightFamilyCatalog.FileName);
                File.WriteAllText(catalogFile, "{ not json");
                List<string> problems = [];

                // Act
                var families = CpFlightFamilyCatalog.LoadFolder(folder, problems);

                // Assert
                Assert.IsEmpty(families);
                Assert.HasCount(1, problems);
                StringAssert.StartsWith(problems[0], catalogFile);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        // Not parallel: other tests read the default model from the same static catalogue.
        [TestMethod]
        [DoNotParallelize]
        public void FindFamilyOfAndFindModel_ShouldAnswerFromTheCatalog_WhenTheCatalogIsSet()
        {
            // Arrange
            var family = new CpFlightFamilyInfo("MCP", "Test family", CpFlightFamilyInfo.McpAsciiProtocol, [new CpFlightFamilyModel("ONE", 9600)]);
            CpFlightFamilyCatalog.Use([family]);

            try
            {
                // Act / Assert
                Assert.AreSame(family, CpFlightFamilyCatalog.FindFamilyOf("ONE"));
                Assert.AreEqual(9600, CpFlightFamilyCatalog.FindModel("ONE").BaudRate);
                Assert.IsNull(CpFlightFamilyCatalog.FindFamilyOf("OTHER"));
                Assert.AreEqual("ONE", CpFlightFamilyCatalog.DefaultModel);
                Assert.IsNull(CpFlightFamilyCatalog.FindModel("OTHER"));
                Assert.IsEmpty(CpFlightFamilyCatalog.Problems);
            }
            finally
            {
                CpFlightFamilyCatalog.Reload(TestDevices.DeviceFolder);
            }
        }

        #endregion

        [TestMethod]
        public void Constructor_ShouldNotOpenThePort_WhenABaudRateIsGiven()
        {
            // Act
            using var transport = new CpFlightSerialTransport("COM99", null, 9600);

            // Assert
            Assert.IsFalse(transport.IsOpen);
        }
    }
}
