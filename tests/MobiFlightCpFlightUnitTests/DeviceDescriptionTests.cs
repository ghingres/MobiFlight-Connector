using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Schema;

namespace MobiFlightCpFlight.Protocol.Tests
{
    [TestClass]
    public class DeviceDescriptionTests
    {
        private const string MinimalOutputs = "[{\"Id\":\"N1\",\"Component\":21,\"Kind\":\"Led\"}]";
        private const string MinimalDisplays = "[{\"Index\":1,\"Id\":\"LCD ONE\",\"Label\":\"ONE\"}]";
        private const string MinimalKeys = "[{\"Id\":10,\"Label\":\"SPD INTV\",\"Kind\":\"Momentary\"}]";

        private static JSchema LoadShippedSchema()
            => CpFlightDeviceDescriptionLoader.LoadSchema(Path.Combine(TestDevices.DeviceFolder, CpFlightDeviceDescriptionLoader.SchemaFileName));

        /// <summary>Builds the text of a description file; every part can be replaced to create one specific mistake.</summary>
        private static string DescriptionJson(string keys = MinimalKeys, string outputs = MinimalOutputs, string displays = MinimalDisplays, string model = "TEST1", string connections = null)
            => "{\"Model\":\"" + model + "\",\"Label\":\"Test panel\","
                + (connections is null ? string.Empty : "\"Connections\":" + connections + ",")
                + "\"Keys\":" + keys + ",\"Outputs\":" + outputs + ",\"Displays\":" + displays + "}";

        private static CpFlightDeviceDescriptionException ParseExpectingFailure(string json)
            => Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(
                () => CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "test.cpflight.json"));

        #region Display test fields

        private const string WindowOutputs = "[{\"Id\":\"N1\",\"Component\":21,\"Kind\":\"Led\"},{\"Id\":\"WIN\",\"Component\":5,\"Kind\":\"DisplayWindow\"}]";

        [TestMethod]
        public void Parse_ShouldReadTheTestFieldsOfADisplay_WhenTheFileGivesThem()
        {
            // Arrange
            string displays = "[{\"Index\":5,\"Id\":\"LCD FIVE\",\"Label\":\"FIVE\","
                + "\"TestValues\":[\"1800\",\"-5800\"],\"StartValue\":\"1800\","
                + "\"BeforeTest\":[{\"Output\":\"WIN\",\"State\":1},{\"Output\":\"N1\",\"State\":1}],"
                + "\"AfterTest\":[{\"Output\":\"N1\",\"State\":0},{\"Output\":\"WIN\",\"State\":0}]}]";

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(outputs: WindowOutputs, displays: displays), LoadShippedSchema(), "test.cpflight.json");

            // Assert: the order of the lists is the order they are applied in.
            var display = device.FindDisplay(5);
            CollectionAssert.AreEqual(new[] { "1800", "-5800" }, display.TestValues.ToArray());
            Assert.AreEqual("1800", display.StartValue);
            CollectionAssert.AreEqual(new[] { "WIN", "N1" }, display.BeforeTest.Select(requirement => requirement.OutputId).ToArray());
            CollectionAssert.AreEqual(new[] { "N1", "WIN" }, display.AfterTest.Select(requirement => requirement.OutputId).ToArray());
            Assert.AreEqual(0, display.AfterTest[0].State);
        }

        [TestMethod]
        public void Parse_ShouldGiveEmptyTestFields_WhenTheFileLeavesThemOut()
        {
            // Arrange
            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(), LoadShippedSchema(), "test.cpflight.json");

            // Assert
            var display = device.FindDisplay(1);
            Assert.IsEmpty(display.TestValues);
            Assert.IsEmpty(display.BeforeTest);
            Assert.IsEmpty(display.AfterTest);
            Assert.AreEqual(string.Empty, display.StartValue);
        }

        [TestMethod]
        [DataRow("BeforeTest")]
        [DataRow("AfterTest")]
        public void Parse_ShouldNameTheDisplayAndTheOutput_WhenAListPointsAtAnUnknownOutput(string listName)
        {
            // Arrange
            string displays = "[{\"Index\":5,\"Id\":\"LCD FIVE\",\"Label\":\"FIVE\",\"" + listName + "\":[{\"Output\":\"NO SUCH\",\"State\":1}]}]";

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(displays: displays));

            // Assert
            StringAssert.Contains(exception.Message, "LCD FIVE");
            StringAssert.Contains(exception.Message, "NO SUCH");
            StringAssert.Contains(exception.Message, listName);
        }

        [TestMethod]
        [DataRow("TestValues", "[\"abc\"]")]
        [DataRow("StartValue", "\"abc\"")]
        public void Parse_ShouldNameTheDisplayAndTheValue_WhenTheWindowCannotShowIt(string field, string json)
        {
            // Arrange
            string displays = "[{\"Index\":3,\"Id\":\"LCD THREE\",\"Label\":\"THREE\",\"" + field + "\":" + json + "}]";

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(displays: displays));

            // Assert
            StringAssert.Contains(exception.Message, "LCD THREE");
        }

        [TestMethod]
        public void Parse_ShouldRefuseAStateOtherThanZeroOrOne_WhenAListEntryHasOne()
        {
            // Arrange
            string displays = "[{\"Index\":5,\"Id\":\"LCD FIVE\",\"Label\":\"FIVE\",\"BeforeTest\":[{\"Output\":\"N1\",\"State\":2}]}]";

            // Act
            // Assert
            ParseExpectingFailure(DescriptionJson(displays: displays));
        }

        [TestMethod]
        public void Parse_ShouldIgnoreAComment_WhenTheFileCarriesOne()
        {
            // Arrange
            string json = DescriptionJson().Replace("{\"Model\"", "{\"$comment\":\"How to maintain this file\",\"Model\"");

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "test.cpflight.json");

            // Assert
            Assert.AreEqual("TEST1", device.Model);
        }

        [TestMethod]
        public void ShippedEl_ShouldListWhatEachWindowNeeds_WhenTheSpeedAndVerticalSpeedWindowsAreRead()
        {
            // Arrange
            var el = TestDevices.Mcp737el();

            // Act
            var speed = el.FindDisplayById("LCD SPEED");
            var verticalSpeed = el.FindDisplayById("LCD VERTICAL SPEED");
            var heading = el.FindDisplayById("LCD HEADING");

            // Assert: the V/S window and its LED go on in this order and off again in the reverse order.
            CollectionAssert.AreEqual(new[] { "SPEED WINDOW" }, speed.BeforeTest.Select(requirement => requirement.OutputId).ToArray());
            Assert.IsEmpty(speed.AfterTest);
            CollectionAssert.AreEqual(new[] { "V/S WINDOW", "V/S" }, verticalSpeed.BeforeTest.Select(requirement => requirement.OutputId).ToArray());
            CollectionAssert.AreEqual(new[] { "V/S", "V/S WINDOW" }, verticalSpeed.AfterTest.Select(requirement => requirement.OutputId).ToArray());
            Assert.IsTrue(verticalSpeed.AfterTest.All(requirement => requirement.State == 0));
            Assert.AreEqual("1800", verticalSpeed.StartValue);
            Assert.IsEmpty(heading.BeforeTest);
            Assert.IsEmpty(heading.AfterTest);
        }

        [TestMethod]
        [DataRow("mcp737el.cpflight.json")]
        [DataRow("mcp737ng.cpflight.json")]
        [DataRow("mcp737pro.cpflight.json")]
        public void ShippedFiles_ShouldGiveEveryWindowTwoTestValues_WhenTheFolderIsRead(string fileName)
        {
            // Arrange
            var device = CpFlightDeviceDescriptionLoader.Parse(
                File.ReadAllText(Path.Combine(TestDevices.DeviceFolder, fileName)), LoadShippedSchema(), fileName);

            // Act
            // Assert
            Assert.HasCount(6, device.Displays);
            foreach (var display in device.Displays)
            {
                Assert.HasCount(2, display.TestValues, display.DisplayId);
            }
        }

        #endregion

        #region Shipped device files

        [TestMethod]
        public void ShippedFiles_ShouldLoadWithoutProblems_WhenTheFolderIsRead()
        {
            // Arrange
            List<string> problems = [];

            // Act
            var devices = CpFlightDeviceDescriptionLoader.LoadFolder(TestDevices.DeviceFolder, problems);

            // Assert
            Assert.IsEmpty(problems, string.Join(" ", problems));
            CollectionAssert.AreEquivalent(new[] { "MCP737EL", "MCP737NG", "MCP737PRO" }, devices.Select(device => device.Model).ToArray());
        }

        [TestMethod]
        [DataRow("MCP737NG")]
        [DataRow("MCP737PRO")]
        public void ShippedFiles_ShouldHaveTheSameKeysOutputsAndDisplaysAsTheEl_WhenCompared(string model)
        {
            // Arrange: the MCP737 models speak the same commands; the files only differ in descriptions and connections.
            var el = TestDevices.Mcp737el();

            // Act
            var device = TestDevices.Load(model);

            // Assert
            CollectionAssert.AreEqual(el.Keys.Select(key => (key.KeyId, key.Label, key.Kind)).ToList(), device.Keys.Select(key => (key.KeyId, key.Label, key.Kind)).ToList());
            CollectionAssert.AreEqual(el.Outputs.Select(output => (output.Id, output.Component, output.Kind)).ToList(), device.Outputs.Select(output => (output.Id, output.Component, output.Kind)).ToList());
            CollectionAssert.AreEqual(el.Displays.Select(display => (display.DisplayIndex, display.DisplayId)).ToList(), device.Displays.Select(display => (display.DisplayIndex, display.DisplayId)).ToList());
        }

        [TestMethod]
        [DataRow("MCP737EL", false)]
        [DataRow("MCP737NG", false)]
        [DataRow("MCP737PRO", true)]
        public void ShippedFiles_ShouldOfferTcpOnlyForThePro_WhenConnectionsAreRead(string model, bool expectedTcp)
        {
            // Arrange
            // Act
            var device = TestDevices.Load(model);

            // Assert
            Assert.IsTrue(device.SupportsConnection(CpFlightEndpointType.Serial));
            Assert.AreEqual(expectedTcp, device.SupportsConnection(CpFlightEndpointType.Tcp));
        }

        [TestMethod]
        public void Mcp737el_ShouldHaveTheExpectedEntries_WhenLoaded()
        {
            // Arrange
            // Act
            var device = TestDevices.Mcp737el();

            // Assert
            Assert.HasCount(26, device.Keys);
            Assert.HasCount(24, device.Outputs);
            Assert.HasCount(6, device.Displays);
            CollectionAssert.AreEqual(new[] { 17, 19, 37, 40 }, device.SwitchGroups.ToArray());
        }

        [TestMethod]
        [DataRow("MCP737EL", "cpflight_mcp737el.joystick.json")]
        [DataRow("MCP737NG", "cpflight_mcp737ng.joystick.json")]
        [DataRow("MCP737PRO", "cpflight_mcp737pro.joystick.json")]
        public void ShippedFiles_ShouldMatchTheMobiFlightJoystickDefinition_WhenCompared(string model, string definitionFileName)
        {
            // Arrange
            var definitionFile = Path.Combine(TestDevices.DeviceFolder, definitionFileName);
            var definition = JObject.Parse(File.ReadAllText(definitionFile));
            var device = TestDevices.Load(model);

            // Act
            var buttonIds = definition["Inputs"].Where(input => (string)input["Type"] == "Button").Select(input => (int)input["Id"]).OrderBy(id => id).ToList();
            var axisIds = definition["Inputs"].Where(input => (string)input["Type"] == "Axis").Select(input => (int)input["Id"]).OrderBy(id => id).ToList();
            var outputIds = definition["Outputs"].Select(output => (string)output["Id"]).OrderBy(id => id, StringComparer.Ordinal).ToList();

            var expectedButtonIds = device.Keys.Where(key => key.Kind == CpFlightKeyKind.Momentary).Select(key => key.KeyId)
                .Concat(device.SwitchGroups).OrderBy(id => id).ToList();
            // Axis ids 48 to 53 are the usages X to RotationZ, in the order of the displays V01 to V06.
            // Axis id 54 (Slider1) is the bank angle selector, reported as V09: it is an input only, so no display
            // describes it. MobiFlight only accepts axis ids 48 to 55.
            const int bankAngleAxisId = 54;
            var expectedAxisIds = device.Displays.Select(display => display.DisplayIndex + 47).Append(bankAngleAxisId).OrderBy(id => id).ToList();
            var expectedOutputIds = device.Outputs.Select(output => output.Id).Concat(device.Displays.Select(display => display.DisplayId))
                .OrderBy(id => id, StringComparer.Ordinal).ToList();

            // Assert
            CollectionAssert.AreEqual(expectedButtonIds, buttonIds);
            CollectionAssert.AreEqual(expectedAxisIds, axisIds);
            CollectionAssert.AreEqual(expectedOutputIds, outputIds);
            Assert.AreEqual("CPFlight " + model, (string)definition["InstanceName"]);
        }

        [TestMethod]
        [DataRow("cpflight_mcp737el.joystick.json")]
        [DataRow("cpflight_mcp737ng.joystick.json")]
        [DataRow("cpflight_mcp737pro.joystick.json")]
        public void ShippedFiles_ShouldUseOnlyAxisIdsMobiFlightAccepts_WhenJoystickDefinitionIsRead(string definitionFileName)
        {
            // Arrange: MobiFlight can only name axis ids 48 to 55 (X, Y, Z, RotationX, RotationY, RotationZ, Slider1, Slider2).
            var definitionFile = Path.Combine(TestDevices.DeviceFolder, definitionFileName);
            var definition = JObject.Parse(File.ReadAllText(definitionFile));

            // Act
            var axisIds = definition["Inputs"].Where(input => (string)input["Type"] == "Axis").Select(input => (int)input["Id"]).ToList();

            // Assert
            Assert.IsTrue(axisIds.All(id => id >= 48 && id <= 55), "Axis ids: " + string.Join(", ", axisIds));
        }

        [TestMethod]
        public void Mcp737el_ShouldKeepLampTestAndBacklightOutOfTheRepeat_WhenDefaultsAreApplied()
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            var lampTest = device.FindOutput("LAMP TEST");
            var backlight = device.FindOutput("BACKLIGHT");
            var lnav = device.FindOutput("LNAV");

            // Assert
            Assert.IsFalse(lampTest.VerifyAfterSend);
            Assert.IsFalse(backlight.VerifyAfterSend);
            Assert.IsTrue(lnav.VerifyAfterSend);
        }

        [TestMethod]
        [DataRow("BATTERY", false)]
        [DataRow("A/T DISENGAGE", false)]
        [DataRow("SPEED WINDOW", false)]
        [DataRow("V/S WINDOW", false)]
        [DataRow("LNAV", true)]
        [DataRow("IAS/MACH MODE", true)]
        [DataRow("SPEED LETTER", true)]
        [DataRow("LAMP TEST", true)]
        public void Mcp737el_ShouldClearOutputsAtStop_WhenTheyAreNotBatteryOrDisengage(string outputId, bool expectedClearAtStop)
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            var clearAtStop = device.FindOutput(outputId).ClearAtStop;

            // Assert
            Assert.AreEqual(expectedClearAtStop, clearAtStop);
        }

        #endregion

        #region Parse

        [TestMethod]
        public void Parse_ShouldReturnDescription_WhenFileIsValid()
        {
            // Arrange
            var json = DescriptionJson();

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "test.cpflight.json");

            // Assert
            Assert.AreEqual("TEST1", device.Model);
            Assert.AreEqual("N1", device.FindOutput("N1").Id);
            Assert.AreEqual("SPD INTV", device.FindKey(10).Label);
            Assert.AreEqual("ONE", device.FindDisplay(1).Label);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTextIsNotJson()
        {
            // Arrange
            var json = "{ this is not json";

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            StringAssert.Contains(failure.Message, "not valid JSON");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenKeyKindIsUnknown()
        {
            // Arrange
            var json = DescriptionJson(keys: "[{\"Id\":10,\"Label\":\"SPD INTV\",\"Kind\":\"Toggle\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenRequiredFieldIsMissing()
        {
            // Arrange
            var json = DescriptionJson(outputs: "[{\"Id\":\"N1\",\"Kind\":\"Led\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenFieldIsNotInTheSchema()
        {
            // Arrange
            var json = DescriptionJson(outputs: "[{\"Id\":\"N1\",\"Component\":21,\"Kind\":\"Led\",\"Colour\":\"red\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenSwitchOnKeyHasNoOffKey()
        {
            // Arrange
            var json = DescriptionJson(keys: "[{\"Id\":17,\"Label\":\"FD ON\",\"Kind\":\"SwitchOn\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.HasCount(1, failure.Problems);
            StringAssert.Contains(failure.Problems[0], "key 18");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenSwitchOffKeyHasNoOnKey()
        {
            // Arrange
            var json = DescriptionJson(keys: "[{\"Id\":18,\"Label\":\"FD OFF\",\"Kind\":\"SwitchOff\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.HasCount(1, failure.Problems);
            StringAssert.Contains(failure.Problems[0], "key 17");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenKeyIdIsUsedTwice()
        {
            // Arrange
            var json = DescriptionJson(keys: "[{\"Id\":10,\"Label\":\"A\",\"Kind\":\"Momentary\"},{\"Id\":10,\"Label\":\"B\",\"Kind\":\"Momentary\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.HasCount(1, failure.Problems);
            StringAssert.Contains(failure.Problems[0], "Duplicate key id 10");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenOutputComponentIsUsedTwice()
        {
            // Arrange
            var json = DescriptionJson(outputs: "[{\"Id\":\"A\",\"Component\":21,\"Kind\":\"Led\"},{\"Id\":\"B\",\"Component\":21,\"Kind\":\"Led\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.HasCount(1, failure.Problems);
            StringAssert.Contains(failure.Problems[0], "Duplicate output component number 21");
        }

        [TestMethod]
        public void Parse_ShouldAccept_WhenWindowComponentEqualsLedComponent()
        {
            // Arrange
            var json = DescriptionJson(outputs: "[{\"Id\":\"LED\",\"Component\":2,\"Kind\":\"Led\"},{\"Id\":\"WINDOW\",\"Component\":2,\"Kind\":\"DisplayWindow\"}]");

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "test.cpflight.json");

            // Assert
            Assert.AreEqual("L0102", device.FindOutput("LED").ToCommand(1));
            Assert.AreEqual("X1102", device.FindOutput("WINDOW").ToCommand(1));
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenWindowComponentIsUsedTwice()
        {
            // Arrange
            var json = DescriptionJson(outputs: "[{\"Id\":\"A\",\"Component\":2,\"Kind\":\"DisplayWindow\"},{\"Id\":\"B\",\"Component\":2,\"Kind\":\"DisplayWindow\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.HasCount(1, failure.Problems);
            StringAssert.Contains(failure.Problems[0], "Duplicate display window component number 2");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenDisplayIdClashesWithOutputId()
        {
            // Arrange
            var json = DescriptionJson(displays: "[{\"Index\":1,\"Id\":\"N1\",\"Label\":\"ONE\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.HasCount(1, failure.Problems);
            StringAssert.Contains(failure.Problems[0], "Display id 'N1'");
        }

        [TestMethod]
        public void Parse_ShouldHonourExplicitFlags_WhenFileSetsThem()
        {
            // Arrange
            var json = DescriptionJson(outputs: "[{\"Id\":\"N1\",\"Component\":21,\"Kind\":\"Led\",\"VerifyAfterSend\":false,\"ClearAtStop\":false}]");

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "test.cpflight.json");

            // Assert
            Assert.IsFalse(device.FindOutput("N1").VerifyAfterSend);
            Assert.IsFalse(device.FindOutput("N1").ClearAtStop);
        }

        [TestMethod]
        public void Parse_ShouldDefaultToUsbOnly_WhenTheFileHasNoConnections()
        {
            // Arrange
            var json = DescriptionJson();

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "test.cpflight.json");

            // Assert
            CollectionAssert.AreEqual(new[] { CpFlightEndpointType.Serial }, device.Connections.ToArray());
            Assert.IsFalse(device.SupportsConnection(CpFlightEndpointType.Tcp));
        }

        [TestMethod]
        public void Parse_ShouldReadTheConnections_WhenTheFileListsThem()
        {
            // Arrange
            var json = DescriptionJson(connections: "[\"Serial\",\"Tcp\"]");

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "test.cpflight.json");

            // Assert
            CollectionAssert.AreEqual(new[] { CpFlightEndpointType.Serial, CpFlightEndpointType.Tcp }, device.Connections.ToArray());
            Assert.IsTrue(device.SupportsConnection(CpFlightEndpointType.Tcp));
        }

        [TestMethod]
        [DataRow("[]")]
        [DataRow("[\"Usb\"]")]
        [DataRow("[\"Serial\",\"Serial\"]")]
        public void Parse_ShouldFail_WhenConnectionsAreEmptyUnknownOrRepeated(string connections)
        {
            // Arrange
            var json = DescriptionJson(connections: connections);

            // Act
            var exception = ParseExpectingFailure(json);

            // Assert
            Assert.IsNotEmpty(exception.Problems);
        }

        #endregion

        #region LoadFolder

        [TestMethod]
        public void LoadFolder_ShouldSkipBrokenAndDuplicateFilesAndKeepTheRest_WhenFolderHasSeveralFiles()
        {
            // Arrange
            var folder = Path.Combine(Path.GetTempPath(), "cpflight-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.Copy(Path.Combine(TestDevices.DeviceFolder, CpFlightDeviceDescriptionLoader.SchemaFileName), Path.Combine(folder, CpFlightDeviceDescriptionLoader.SchemaFileName));
                File.WriteAllText(Path.Combine(folder, "good.cpflight.json"), DescriptionJson(model: "GOOD1"));
                File.WriteAllText(Path.Combine(folder, "broken.cpflight.json"), "{ not json");
                // Sorts after good.cpflight.json, so the first file wins and this one is reported.
                File.WriteAllText(Path.Combine(folder, "zz-copy.cpflight.json"), DescriptionJson(model: "GOOD1"));
                List<string> problems = [];

                // Act
                var devices = CpFlightDeviceDescriptionLoader.LoadFolder(folder, problems);

                // Assert
                Assert.HasCount(1, devices);
                Assert.AreEqual("GOOD1", devices[0].Model);
                Assert.HasCount(2, problems);
                Assert.IsTrue(problems.Any(problem => problem.Contains("broken.cpflight.json")));
                Assert.IsTrue(problems.Any(problem => problem.Contains("already described")));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [TestMethod]
        public void LoadFolder_ShouldReportProblem_WhenFolderDoesNotExist()
        {
            // Arrange
            List<string> problems = [];
            var missingFolder = Path.Combine(Path.GetTempPath(), "cpflight-missing-" + Guid.NewGuid().ToString("N"));

            // Act
            var devices = CpFlightDeviceDescriptionLoader.LoadFolder(missingFolder, problems);

            // Assert
            Assert.IsEmpty(devices);
            Assert.HasCount(1, problems);
        }

        [TestMethod]
        public void LoadFolder_ShouldReportProblem_WhenSchemaIsMissing()
        {
            // Arrange
            var folder = Path.Combine(Path.GetTempPath(), "cpflight-noschema-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllText(Path.Combine(folder, "good.cpflight.json"), DescriptionJson());
                List<string> problems = [];

                // Act
                var devices = CpFlightDeviceDescriptionLoader.LoadFolder(folder, problems);

                // Assert
                Assert.IsEmpty(devices);
                Assert.HasCount(1, problems);
                StringAssert.Contains(problems[0], CpFlightDeviceDescriptionLoader.SchemaFileName);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        #endregion

        #region Documentation

        [TestMethod]
        public void ToMarkdown_ShouldListEveryKeyOutputAndDisplay_WhenGenerated()
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            var markdown = CpFlightDeviceDocumentation.ToMarkdown(device);

            // Assert
            foreach (var key in device.Keys) StringAssert.Contains(markdown, "| K" + key.KeyId.ToString("D3") + " |");
            foreach (var output in device.Outputs) StringAssert.Contains(markdown, "| " + output.Id + " | " + output.Component.ToString("D2") + " |");
            foreach (var display in device.Displays) StringAssert.Contains(markdown, "| V" + display.DisplayIndex.ToString("D2") + " |");
        }

        [TestMethod]
        [DataRow("MCP737EL", "mcp737el")]
        [DataRow("MCP737NG", "mcp737ng")]
        [DataRow("MCP737PRO", "mcp737pro")]
        public void ToMarkdown_ShouldMatchTheCheckedInPage_WhenDeviceFileIsUnchanged(string model, string pageName)
        {
            // Arrange
            var pagePath = Path.Combine(TestDevices.RepositoryRoot, "docs", "cpflight", pageName + ".md");
            var checkedInPage = File.ReadAllText(pagePath).Replace("\r\n", "\n");

            // Act
            var generatedPage = CpFlightDeviceDocumentation.ToMarkdown(TestDevices.Load(model));

            // Assert
            Assert.AreEqual(checkedInPage, generatedPage,
                $"docs/cpflight/{pageName}.md is out of date. Replace it with the text CpFlightDeviceDocumentation.ToMarkdown produces for {pageName}.cpflight.json.");
        }

        #endregion
    }
}
