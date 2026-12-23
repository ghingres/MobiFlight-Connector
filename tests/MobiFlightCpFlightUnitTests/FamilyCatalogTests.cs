using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests;
using Newtonsoft.Json.Schema;

namespace MobiFlightCpFlight.Protocol.Tests
{
    /// <summary>Tests the device family catalogue (cpflight-families.json): its shape, its rules and its match with the device files.</summary>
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
            var deviceModels = CpFlightDeviceDescriptionLoader.LoadFolder(TestDevices.DeviceFolder, problems).Select(device => device.Model).ToList();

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
            CollectionAssert.AreEqual(new[] { CpFlightFamilyInfo.McpAsciiProtocol }, protocols);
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

        [TestMethod]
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
