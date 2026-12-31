using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Schema;

namespace MobiFlightCpFlight.Protocol.Tests
{
    [TestClass]
    public class DeviceDescriptionTests
    {
        private const string MinimalOutputs = "[{\"Id\":\"N1\",\"States\":{\"0\":\"L1121\",\"1\":\"L0121\"}}]";
        private const string MinimalDisplays = "[{\"Command\":\"V01\",\"Id\":\"LCD ONE\",\"Label\":\"ONE\",\"Format\":{\"Kind\":\"Degrees\"}}]";
        private const string MinimalKeys = "[{\"Command\":\"K010\",\"Button\":10,\"Label\":\"SPD INTV\",\"Kind\":\"Momentary\"}]";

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

        private const string WindowOutputs = "[{\"Id\":\"N1\",\"States\":{\"0\":\"L1121\",\"1\":\"L0121\"}},{\"Id\":\"WIN\",\"States\":{\"0\":\"X1005\",\"1\":\"X1105\"}}]";

        [TestMethod]
        public void Parse_ShouldReadTheTestFieldsOfADisplay_WhenTheFileGivesThem()
        {
            // Arrange
            string displays = "[{\"Command\":\"V05\",\"Id\":\"LCD FIVE\",\"Label\":\"FIVE\",\"Format\":{\"Kind\":\"SignedNumber\",\"Min\":-6000,\"Max\":6000,\"Digits\":4},"
                + "\"TestValues\":[\"1800\",\"-5800\"],\"StartValue\":\"1800\","
                + "\"BeforeTest\":[{\"Output\":\"WIN\",\"State\":1},{\"Output\":\"N1\",\"State\":1}],"
                + "\"AfterTest\":[{\"Output\":\"N1\",\"State\":0},{\"Output\":\"WIN\",\"State\":0}]}]";

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(outputs: WindowOutputs, displays: displays), LoadShippedSchema(), "test.cpflight.json");

            // Assert: the order of the lists is the order they are applied in.
            var display = device.FindDisplay("V05");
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
            var display = device.FindDisplay("V01");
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
            string displays = "[{\"Command\":\"V05\",\"Id\":\"LCD FIVE\",\"Label\":\"FIVE\",\"Format\":{\"Kind\":\"SignedNumber\",\"Min\":-6000,\"Max\":6000,\"Digits\":4},\"" + listName + "\":[{\"Output\":\"NO SUCH\",\"State\":1}]}]";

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
            string displays = "[{\"Command\":\"V03\",\"Id\":\"LCD THREE\",\"Label\":\"THREE\",\"Format\":{\"Kind\":\"Degrees\"},\"" + field + "\":" + json + "}]";

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(displays: displays));

            // Assert
            StringAssert.Contains(exception.Message, "LCD THREE");
        }

        [TestMethod]
        public void Parse_ShouldRefuseAStateOtherThanZeroOrOne_WhenAListEntryHasOne()
        {
            // Arrange
            string displays = "[{\"Command\":\"V05\",\"Id\":\"LCD FIVE\",\"Label\":\"FIVE\",\"Format\":{\"Kind\":\"SignedNumber\",\"Min\":-6000,\"Max\":6000,\"Digits\":4},\"BeforeTest\":[{\"Output\":\"N1\",\"State\":2}]}]";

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
        [DataRow("device.mcp737el.json")]
        [DataRow("device.mcp737ng.json")]
        [DataRow("device.mcp737pro.json")]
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

        #region Display format

        [TestMethod]
        [DataRow("{\"Kind\":\"Number\",\"Min\":10,\"Max\":10,\"Digits\":2}", "not below its Max")]
        [DataRow("{\"Kind\":\"Number\",\"Min\":-1,\"Max\":10,\"Digits\":2}", "use SignedNumber")]
        [DataRow("{\"Kind\":\"SignedNumber\",\"Min\":-6000,\"Max\":600,\"Digits\":3}", "need 4 digits")]
        [DataRow("{\"Kind\":\"SpeedOrMach\",\"Min\":100,\"Max\":400,\"MachMin\":0.9,\"MachMax\":0.4}", "MachMin")]
        [DataRow("{\"Kind\":\"Number\",\"Min\":0,\"Max\":10}", "Format")]
        [DataRow("{\"Kind\":\"Degrees\",\"Max\":10}", "Format")]
        public void Parse_ShouldFail_WhenTheFormatOfADisplayIsWrong(string format, string expectedInMessage)
        {
            // Arrange
            string displays = "[{\"Command\":\"V01\",\"Id\":\"LCD ONE\",\"Label\":\"W\",\"Format\":" + format + "}]";

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(displays: displays));

            // Assert
            StringAssert.Contains(exception.Message, expectedInMessage);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenADisplayHasNoFormat()
        {
            // Arrange
            // Act
            var exception = ParseExpectingFailure(DescriptionJson(displays: "[{\"Command\":\"V01\",\"Id\":\"LCD ONE\",\"Label\":\"W\"}]"));

            // Assert
            StringAssert.Contains(exception.Message, "Format");
        }

        [TestMethod]
        [DataRow("1234", 1, "V01+0999")]
        [DataRow("1234", 25, "V01+0975")]
        [DataRow("-77", 25, "V01-0075")]
        [DataRow("-3000", 25, "V01-2000")]
        public void TryFormat_ShouldUseTheLimitsOfTheFile_WhenTheyDifferFromTheMcp737(string text, int step, string expected)
        {
            // Arrange
            string format = "{\"Kind\":\"SignedNumber\",\"Min\":-2000,\"Max\":999,\"Digits\":4,\"Step\":" + step + "}";
            string displays = "[{\"Command\":\"V01\",\"Id\":\"LCD ONE\",\"Label\":\"W\",\"Format\":" + format + "}]";
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(displays: displays), LoadShippedSchema(), "device.test.json");

            // Act
            CpFlightMcp737DisplayFormatter.TryFormat(device.FindDisplay("V01"), text, out string command);

            // Assert
            Assert.AreEqual(expected, command);
        }

        #endregion

        #region Timing

        [TestMethod]
        [DataRow("", 500, 300, 300, 5000, 2000, 1000)]
        [DataRow("\"Timing\":{\"KnobHoldMs\":700},", 700, 300, 300, 5000, 2000, 1000)]
        [DataRow("\"Timing\":{\"KnobHoldMs\":0,\"LedVerifyMs\":250,\"CommandSettleMs\":400,\"SwitchResendMs\":20000,\"WriteStallMs\":3000,\"CloseWaitMs\":500},", 0, 250, 400, 20000, 3000, 500)]
        public void Parse_ShouldReadTheTimings_WhenTheFileGivesSomeOrNone(string timing, int knobHoldMs, int ledVerifyMs, int commandSettleMs, int switchResendMs, int writeStallMs, int closeWaitMs)
        {
            // Arrange
            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(WithEntries(timing, DescriptionJson()), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.AreEqual(knobHoldMs, device.Timing.KnobHold.TotalMilliseconds);
            Assert.AreEqual(ledVerifyMs, device.Timing.LedVerify.TotalMilliseconds);
            Assert.AreEqual(commandSettleMs, device.Timing.CommandSettle.TotalMilliseconds);
            Assert.AreEqual(switchResendMs, device.Timing.SwitchResend.TotalMilliseconds);
            Assert.AreEqual(writeStallMs, device.Timing.WriteStall.TotalMilliseconds);
            Assert.AreEqual(closeWaitMs, device.Timing.CloseWait.TotalMilliseconds);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTheCommandsWouldComeTooFastForThePanel()
        {
            // Arrange
            // Act
            var exception = ParseExpectingFailure(WithEntries("\"Timing\":{\"CommandSettleMs\":299},", DescriptionJson()));

            // Assert
            StringAssert.Contains(exception.Message, "CommandSettleMs");
        }

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        [DataRow("MCP737PRO")]
        public void ShippedFiles_ShouldKeepTheTimingsThatWereInCode_WhenLoaded(string model)
        {
            // Arrange
            // Act
            var timing = TestDevices.Load(model).Timing;

            // Assert
            Assert.AreEqual(500, timing.KnobHold.TotalMilliseconds);
            Assert.AreEqual(300, timing.LedVerify.TotalMilliseconds);
            Assert.AreEqual(300, timing.CommandSettle.TotalMilliseconds);
        }

        #endregion

        #region StateAfterStart and SendFirst

        [TestMethod]
        [DataRow("", null, false)]
        [DataRow(",\"StateAfterStart\":0,\"SendFirst\":true", 0, true)]
        public void Parse_ShouldReadTheStartFields_WhenAnOutputHasThem(string startEntries, int? expectedState, bool expectedFirst)
        {
            // Arrange
            string outputs = "[{\"Id\":\"LAMP\",\"States\":{\"0\":\"L1121\",\"1\":\"L0121\"}" + startEntries + "}]";

            // Act
            var output = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(outputs: outputs), LoadShippedSchema(), "device.test.json").FindOutput("LAMP");

            // Assert
            Assert.AreEqual(expectedState, output.StateAfterStart);
            Assert.AreEqual(expectedFirst, output.SendFirst);
        }

        private const string PowerOutput = "{\"Id\":\"BATTERY\",\"States\":{\"0\":\"L1195\",\"1\":\"L0195\"},\"StateAfterStart\":1,\"PanelPower\":true}";

        [TestMethod]
        public void Parse_ShouldReadPanelPower_WhenAnOutputHasIt()
        {
            // Arrange
            string outputs = "[{\"Id\":\"N1\",\"States\":{\"1\":\"L0121\"}}," + PowerOutput + "]";

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(outputs: outputs), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.AreEqual("BATTERY", device.PanelPowerOutput.Id);
            Assert.IsFalse(device.FindOutput("N1").PanelPower);
        }

        [TestMethod]
        [DataRow(",\"StateAfterStart\":1", "", "needs StateAfterStart")]
        [DataRow("\"0\":\"L1195\",", "", "a command for 0 (off) and for 1 (on)")]
        [DataRow("}", "},{\"Id\":\"SECOND\",\"States\":{\"0\":\"L1194\",\"1\":\"L0194\"},\"StateAfterStart\":1,\"PanelPower\":true}", "but a panel has one")]
        public void Parse_ShouldFail_WhenThePanelPowerIsNotComplete(string oldText, string newText, string expectedInMessage)
        {
            // Arrange: only the last place of the old text is replaced, because a brace also closes the States.
            var position = PowerOutput.LastIndexOf(oldText, StringComparison.Ordinal);
            string output = PowerOutput.Remove(position, oldText.Length).Insert(position, newText);

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(outputs: "[" + output + "]"));

            // Assert
            StringAssert.Contains(exception.Message, expectedInMessage);
        }

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        [DataRow("MCP737PRO")]
        public void ShippedFiles_ShouldStartLitAndSendOnlyTheBatteryFirst_WhenLoaded(string model)
        {
            // Arrange
            var device = TestDevices.Load(model);

            // Act
            var marked = device.Outputs.Where(output => output.SendFirst || output.StateAfterStart is not null).ToList();

            // Assert
            Assert.HasCount(1, marked);
            Assert.AreSame(device.PanelPowerOutput, marked[0]);
            Assert.AreEqual("L0195", marked[0].ToCommand(1));
            Assert.AreEqual(1, marked[0].StateAfterStart);
            Assert.IsTrue(marked[0].SendFirst);
        }

        #endregion

        #region RewritesDisplay

        private const string MachModeOutput = "[{\"Id\":\"MODE\",\"States\":{\"0\":\"L1155\",\"1\":\"L1055\"}REWRITES}]";

        [TestMethod]
        public void Parse_ShouldReadRewritesDisplay_WhenTheOutputNamesADisplay()
        {
            // Arrange
            string outputs = MachModeOutput.Replace("REWRITES", ",\"RewritesDisplay\":\"LCD ONE\"");

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(outputs: outputs), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.AreEqual("LCD ONE", device.FindOutput("MODE").RewritesDisplay);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenRewritesDisplayNamesNoKnownDisplay()
        {
            // Arrange
            string outputs = MachModeOutput.Replace("REWRITES", ",\"RewritesDisplay\":\"LCD NONE\"");

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(outputs: outputs));

            // Assert
            StringAssert.Contains(exception.Message, "LCD NONE");
        }

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        [DataRow("MCP737PRO")]
        public void ShippedFiles_ShouldLinkOnlyTheMachModeToTheSpeedWindow_WhenLoaded(string model)
        {
            // Arrange
            var device = TestDevices.Load(model);

            // Act
            var linked = device.Outputs.Where(output => output.RewritesDisplay is not null).ToList();

            // Assert
            Assert.HasCount(1, linked);
            Assert.AreEqual("IAS/MACH MODE", linked[0].Id);
            Assert.AreEqual("V02", device.FindDisplayById(linked[0].RewritesDisplay).Command);
        }

        #endregion

        #region Joystick block

        private const string JoystickBlock = "\"Joystick\":{\"InstanceName\":\"CPFlight TEST1\",\"VendorId\":\"0x0403\",\"ProductId\":\"0x6001\"},";
        /// <summary>Puts extra top-level entries (each ending with a comma) in front of the text of a description file.</summary>
        private static string WithEntries(string entries, string json) => "{" + entries + json.Substring(1);

        [TestMethod]
        [DataRow("", CpFlightJoystickMode.Use)]
        [DataRow(",\"Mode\":\"use\"", CpFlightJoystickMode.Use)]
        [DataRow(",\"Mode\":\"override\"", CpFlightJoystickMode.Override)]
        public void Parse_ShouldReadTheJoystickBlock_WhenTheFileHasOne(string modeEntry, CpFlightJoystickMode expectedMode)
        {
            // Arrange
            string block = JoystickBlock.Replace("\"0x6001\"", "\"0x6001\"" + modeEntry);

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(WithEntries(block, DescriptionJson()), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.AreEqual("CPFlight TEST1", device.Joystick.InstanceName);
            Assert.AreEqual(0x0403, device.Joystick.VendorId);
            Assert.AreEqual(0x6001, device.Joystick.ProductId);
            Assert.AreEqual(expectedMode, device.Joystick.Mode);
        }

        [TestMethod]
        public void Parse_ShouldGiveNoJoystickAndNoEncoders_WhenTheFileLeavesThemOut()
        {
            // Arrange
            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.IsNull(device.Joystick);
            Assert.IsEmpty(device.Encoders);
        }

        [TestMethod]
        [DataRow("CPFlight TEST1", "CPFlight OTHER", "CPFlight TEST1")]
        [DataRow("0x0403", "0403", "VendorId")]
        [DataRow("\"0x6001\"", "\"0x6001\",\"Mode\":\"maybe\"", "Mode")]
        public void Parse_ShouldFail_WhenTheJoystickBlockIsWrong(string oldText, string newText, string expectedInMessage)
        {
            // Arrange
            string block = JoystickBlock.Replace(oldText, newText);

            // Act
            var exception = ParseExpectingFailure(WithEntries(block, DescriptionJson()));

            // Assert
            StringAssert.Contains(exception.Message, expectedInMessage);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTheOutputsDoNotFitInAJoystickDefinition()
        {
            // Arrange: 255 outputs and one display, each of which needs its own byte.
            string outputs = "[" + string.Join(",", Enumerable.Range(1, 255).Select(number => "{\"Id\":\"O" + number + "\",\"States\":{\"1\":\"C" + number + "\"}}")) + "]";

            // Act
            var exception = ParseExpectingFailure(WithEntries(JoystickBlock, DescriptionJson(outputs: outputs)));

            // Assert
            StringAssert.Contains(exception.Message, "can hold 255");
        }

        #endregion

        #region Encoders

        /// <summary>The top-level entry of a file with the given encoders.</summary>
        private static string EncodersEntry(string encoders) => "\"Encoders\":[" + encoders + "],";

        [TestMethod]
        [DataRow("V01", 48, "V09", 48, "Duplicate axis id 48")]
        [DataRow("V01", 48, "V01", 49, "Duplicate encoder command V01")]
        [DataRow("V01", 48, "V09", 56, "AxisId")]
        [DataRow("V01", 48, "K009", 49, "Command")]
        public void Parse_ShouldFail_WhenEncodersClashOrAreOutOfRange(string firstCommand, int firstAxisId, string secondCommand, int secondAxisId, string expectedInMessage)
        {
            // Arrange
            string encoders = $"{{\"Command\":\"{firstCommand}\",\"Label\":\"A\",\"AxisId\":{firstAxisId}}},{{\"Command\":\"{secondCommand}\",\"Label\":\"B\",\"AxisId\":{secondAxisId}}}";

            // Act
            var exception = ParseExpectingFailure(WithEntries(EncodersEntry(encoders), DescriptionJson()));

            // Assert
            StringAssert.Contains(exception.Message, expectedInMessage);
        }

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        [DataRow("MCP737PRO")]
        public void FindEncoderByAxisId_ShouldGiveTheSameMessagesAsBefore_WhenAShippedFileIsUsed(string model)
        {
            // Arrange: 48 to 53 are the windows V01 to V06, 54 is the bank angle selector (V09), 55 is not used.
            int[] axisIds = [48, 49, 50, 51, 52, 53, 54, 55];
            string[] expected = ["V01", "V02", "V03", "V04", "V05", "V06", "V09", null];
            var device = TestDevices.Load(model);

            // Act
            var commands = axisIds.Select(axisId => device.FindEncoderByAxisId(axisId)?.Command).ToArray();

            // Assert
            CollectionAssert.AreEqual(expected, commands);
        }

        [TestMethod]
        public void FindEncoderByAxisId_ShouldFollowTheFile_WhenTheAxisIdsHaveAnotherOrder()
        {
            // Arrange
            string encoders = EncodersEntry("{\"Command\":\"V01\",\"Label\":\"ONE\",\"AxisId\":55},{\"Command\":\"V12\",\"Label\":\"BANK\",\"AxisId\":48}");

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(WithEntries(encoders, DescriptionJson()), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.AreEqual("V01", device.FindEncoderByAxisId(55).Command);
            Assert.AreEqual("V12", device.FindEncoderByAxisId(48).Command);
            Assert.IsNull(device.FindEncoderByAxisId(54));
        }

        #endregion

        #region Columns

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        [DataRow("MCP737PRO")]
        public void Columns_ShouldBeWhatTheFilesSaidBefore_WhenTheyFollowFromTheFormat(string model)
        {
            // Arrange
            var device = TestDevices.Load(model);

            // Act
            var columns = device.Displays.Select(display => display.Columns).ToArray();

            // Assert
            CollectionAssert.AreEqual(new[] { 3, 4, 3, 5, 5, 3 }, columns);
        }

        #endregion

        #region Shipped device files

        /// <summary>Everything of an output that changes what the panel is sent, on one line.</summary>
        private static string DescribeOutput(CpFlightOutputInfo output)
            => $"{output.Id} {string.Join(",", output.States.OrderBy(state => state.Key).Select(state => state.Key + "=" + state.Value))} "
                + $"{output.VerifyAfterSend} {output.ClearAtStop} {output.RewritesDisplay} {output.StateAfterStart} {output.SendFirst} {output.PanelPower}";

        [TestMethod]
        public void ShippedFiles_ShouldLoadWithoutProblems_WhenTheFolderIsRead()
        {
            // Arrange
            List<string> problems = [];

            // Act
            var devices = CpFlightDeviceDescriptionLoader.LoadFolder(TestDevices.DeviceFolder, problems);

            // Assert
            Assert.IsEmpty(problems, string.Join(" ", problems));
            CollectionAssert.AreEquivalent(new[] { "CDU737PRO CAPT", "CDU737PRO FO", "MCP737EL", "MCP737NG", "MCP737PRO" }, devices.Select(device => $"{device.Model} {device.SideId}".Trim()).ToArray());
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
            CollectionAssert.AreEqual(el.Keys.Select(key => (key.Command, key.Button, key.Label, key.Kind, key.GroupLabel)).ToList(), device.Keys.Select(key => (key.Command, key.Button, key.Label, key.Kind, key.GroupLabel)).ToList());
            CollectionAssert.AreEqual(el.Outputs.Select(DescribeOutput).ToList(), device.Outputs.Select(DescribeOutput).ToList());
            CollectionAssert.AreEqual(el.Encoders.Select(encoder => (encoder.Command, encoder.Label, encoder.AxisId)).ToList(), device.Encoders.Select(encoder => (encoder.Command, encoder.Label, encoder.AxisId)).ToList());
            CollectionAssert.AreEqual(el.Displays.Select(display => (display.Command, display.DisplayId)).ToList(), device.Displays.Select(display => (display.Command, display.DisplayId)).ToList());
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
            Assert.HasCount(7, device.Encoders);
            CollectionAssert.AreEqual(
                new[] { "FD F/O 17 K017 K018", "A/T ARM 19 K019 K020", "FD CAPT 37 K037 K038", "A/P DISENGAGE 40 K040 K041" },
                device.SwitchGroups.Select(group => $"{group.Label} {group.Button} {group.OnCommand} {group.OffCommand}").ToArray());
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
        [DataRow("IAS/MACH MODE")]
        [DataRow("SPEED LETTER")]
        [DataRow("A/T DISENGAGE")]
        [DataRow("BATTERY")]
        [DataRow("SPEED WINDOW")]
        [DataRow("V/S WINDOW")]
        public void Mcp737el_ShouldNotRepeatAnOutputThatChangesThePanel_WhenLoaded(string outputId)
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            var repeats = device.FindOutput(outputId).VerifyAfterSend;

            // Assert
            Assert.IsFalse(repeats);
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
            Assert.AreEqual("SPD INTV", device.FindKey("K010").Label);
            Assert.AreEqual("ONE", device.FindDisplay("V01").Label);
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
            var json = DescriptionJson(keys: "[{\"Command\":\"K010\",\"Button\":10,\"Label\":\"SPD INTV\",\"Kind\":\"Toggle\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenRequiredFieldIsMissing()
        {
            // Arrange
            var json = DescriptionJson(outputs: "[{\"Id\":\"N1\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenFieldIsNotInTheSchema()
        {
            // Arrange
            var json = DescriptionJson(outputs: "[{\"Id\":\"N1\",\"States\":{\"0\":\"L1121\",\"1\":\"L0121\"},\"Colour\":\"red\"}]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        private const string OnKey = "{\"Command\":\"K017\",\"Button\":17,\"Label\":\"FD ON\",\"Kind\":\"SwitchOn\",\"GroupLabel\":\"FD\"}";
        private const string OffKey = "{\"Command\":\"K099\",\"Label\":\"FD OFF\",\"Kind\":\"SwitchOff\",\"GroupLabel\":\"FD\"}";

        [TestMethod]
        public void Parse_ShouldPairTheKeysByGroupLabel_WhenTheirNumbersDoNotFollowEachOther()
        {
            // Arrange
            var json = DescriptionJson(keys: "[" + OffKey + "," + OnKey + "]");

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "device.test.json");

            // Assert
            var group = device.FindSwitchGroup("K099");
            Assert.AreSame(group, device.FindSwitchGroup("K017"));
            Assert.AreEqual("FD", group.Label);
            Assert.AreEqual(17, group.Button);
            Assert.AreEqual("K017", group.OnCommand);
            Assert.AreEqual("K099", group.OffCommand);
            Assert.AreEqual("FD", device.FindKey("K017").ButtonLabel);
        }

        [TestMethod]
        [DataRow(OnKey, "1 SwitchOn and 0 SwitchOff")]
        [DataRow(OffKey, "0 SwitchOn and 1 SwitchOff")]
        [DataRow(OnKey + "," + OffKey + ",{\"Command\":\"K100\",\"Label\":\"X\",\"Kind\":\"SwitchOff\",\"GroupLabel\":\"FD\"}", "1 SwitchOn and 2 SwitchOff")]
        [DataRow("{\"Command\":\"K100\",\"Label\":\"X\",\"Kind\":\"SwitchOff\"}", "needs the GroupLabel")]
        [DataRow("{\"Command\":\"K100\",\"Button\":1,\"Label\":\"X\",\"Kind\":\"Momentary\",\"GroupLabel\":\"FD\"}", "cannot have a GroupLabel")]
        [DataRow("{\"Command\":\"K100\",\"Label\":\"X\",\"Kind\":\"Momentary\"}", "needs a Button")]
        [DataRow(OnKey + ",{\"Command\":\"K099\",\"Button\":18,\"Label\":\"X\",\"Kind\":\"SwitchOff\",\"GroupLabel\":\"FD\"}", "cannot have a Button")]
        [DataRow("{\"Command\":\"K010\",\"Button\":10,\"Label\":\"A\",\"Kind\":\"Momentary\"},{\"Command\":\"K010\",\"Button\":11,\"Label\":\"B\",\"Kind\":\"Momentary\"}", "Duplicate key command K010")]
        [DataRow("{\"Command\":\"K010\",\"Button\":10,\"Label\":\"A\",\"Kind\":\"Momentary\"},{\"Command\":\"K011\",\"Button\":10,\"Label\":\"B\",\"Kind\":\"Momentary\"}", "Duplicate button number 10")]
        public void Parse_ShouldGiveOneProblem_WhenAKeyBreaksARule(string keys, string expectedInMessage)
        {
            // Arrange
            var json = DescriptionJson(keys: "[" + keys + "]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            Assert.HasCount(1, failure.Problems);
            StringAssert.Contains(failure.Problems[0], expectedInMessage);
        }

        [TestMethod]
        [DataRow("{\"Id\":\"A\",\"States\":{\"1\":\"L0121\"}},{\"Id\":\"B\",\"States\":{\"1\":\"L0121\"}}", "Duplicate output command L0121")]
        [DataRow("{\"Id\":\"A\",\"States\":{}}", "States")]
        [DataRow("{\"Id\":\"A\",\"States\":{\"on\":\"L0121\"}}", "States")]
        [DataRow("{\"Id\":\"A\",\"States\":{\"1\":\" L0121\"}}", "States")]
        public void Parse_ShouldFail_WhenTheStatesOfAnOutputAreWrong(string outputs, string expectedInMessage)
        {
            // Arrange
            var json = DescriptionJson(outputs: "[" + outputs + "]");

            // Act
            var failure = ParseExpectingFailure(json);

            // Assert
            StringAssert.Contains(failure.Message, expectedInMessage);
        }

        [TestMethod]
        public void Parse_ShouldAccept_WhenTwoStatesOfOneOutputHaveTheSameCommand()
        {
            // Arrange
            var json = DescriptionJson(outputs: "[{\"Id\":\"A\",\"States\":{\"0\":\"OFF\",\"1\":\"ON\",\"2\":\"ON\"}}]");

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.AreEqual("ON", device.FindOutput("A").ToCommand(2));
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAWindowNeedsAStateTheOutputDoesNotHave()
        {
            // Arrange
            string outputs = "[{\"Id\":\"N1\",\"States\":{\"1\":\"L0121\"}}]";
            string displays = MinimalDisplays.Replace("}}]", "},\"AfterTest\":[{\"Output\":\"N1\",\"State\":0}]}]");

            // Act
            var failure = ParseExpectingFailure(DescriptionJson(outputs: outputs, displays: displays));

            // Assert
            StringAssert.Contains(failure.Message, "has no such state");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenDisplayIdClashesWithOutputId()
        {
            // Arrange
            var json = DescriptionJson(displays: "[{\"Command\":\"V01\",\"Id\":\"N1\",\"Label\":\"ONE\",\"Format\":{\"Kind\":\"Degrees\"}}]");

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
            var json = DescriptionJson(outputs: "[{\"Id\":\"N1\",\"States\":{\"0\":\"L1121\",\"1\":\"L0121\"},\"VerifyAfterSend\":false,\"ClearAtStop\":false}]");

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
                File.WriteAllText(Path.Combine(folder, "device.good.json"), DescriptionJson(model: "GOOD1"));
                File.WriteAllText(Path.Combine(folder, "device.broken.json"), "{ not json");
                // Sorts after device.good.json, so the first file wins and this one is reported.
                File.WriteAllText(Path.Combine(folder, "device.zz-copy.json"), DescriptionJson(model: "GOOD1"));
                List<string> problems = [];

                // Act
                var devices = CpFlightDeviceDescriptionLoader.LoadFolder(folder, problems);

                // Assert
                Assert.HasCount(1, devices);
                Assert.AreEqual("GOOD1", devices[0].Model);
                Assert.HasCount(2, problems);
                Assert.IsTrue(problems.Any(problem => problem.Contains("device.broken.json")));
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
                File.WriteAllText(Path.Combine(folder, "device.good.json"), DescriptionJson());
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
            foreach (var key in device.Keys) StringAssert.Contains(markdown, "| " + key.Command + " | " + key.Button + " | " + key.Label + " |");
            foreach (var output in device.Outputs) StringAssert.Contains(markdown, "| " + output.Id + " | 0 = ");
            StringAssert.Contains(markdown, "| SPEED LETTER | 0 = L1196, 1 = L0196, 2 = L2196 |");
            StringAssert.Contains(markdown, "| A/T DISENGAGE | 0 = nothing sent, 1 = L0097 |");
            StringAssert.Contains(markdown, "| V03 | HEADING | 50 | LCD HEADING |");
            StringAssert.Contains(markdown, "| V09 | BANK ANGLE | 54 | none |");
            foreach (var display in device.Displays) StringAssert.Contains(markdown, "| " + display.Command + " | " + display.DisplayId + " |");
        }

        [TestMethod]
        [DataRow("MCP737EL", "mcp737el")]
        [DataRow("MCP737NG", "mcp737ng")]
        [DataRow("MCP737PRO", "mcp737pro")]
        [DataRow("CDU737PRO", "cdu737pro")]
        public void ToMarkdown_ShouldMatchTheCheckedInPage_WhenDeviceFileIsUnchanged(string model, string pageName)
        {
            // Arrange
            var pagePath = Path.Combine(TestDevices.RepositoryRoot, "docs", "cpflight", pageName + ".md");
            var checkedInPage = File.ReadAllText(pagePath).Replace("\r\n", "\n");

            // Act
            var generatedPage = CpFlightDeviceDocumentation.ToMarkdown(TestDevices.Load(model));

            // Assert
            Assert.AreEqual(checkedInPage, generatedPage,
                $"docs/cpflight/{pageName}.md is out of date. Replace it with the text CpFlightDeviceDocumentation.ToMarkdown produces for device.{pageName}.json.");
        }

        #endregion
    }
}
