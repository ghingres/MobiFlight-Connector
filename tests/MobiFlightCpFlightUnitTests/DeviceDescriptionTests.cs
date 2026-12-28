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
        private const string MinimalDisplays = "[{\"Index\":1,\"Id\":\"LCD ONE\",\"Label\":\"ONE\",\"Format\":{\"Kind\":\"Degrees\"}}]";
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
            string displays = "[{\"Index\":5,\"Id\":\"LCD FIVE\",\"Label\":\"FIVE\",\"Format\":{\"Kind\":\"SignedNumber\",\"Min\":-6000,\"Max\":6000,\"Digits\":4},"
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
            string displays = "[{\"Index\":5,\"Id\":\"LCD FIVE\",\"Label\":\"FIVE\",\"Format\":{\"Kind\":\"SignedNumber\",\"Min\":-6000,\"Max\":6000,\"Digits\":4},\"" + listName + "\":[{\"Output\":\"NO SUCH\",\"State\":1}]}]";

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
            string displays = "[{\"Index\":3,\"Id\":\"LCD THREE\",\"Label\":\"THREE\",\"Format\":{\"Kind\":\"Degrees\"},\"" + field + "\":" + json + "}]";

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(displays: displays));

            // Assert
            StringAssert.Contains(exception.Message, "LCD THREE");
        }

        [TestMethod]
        public void Parse_ShouldRefuseAStateOtherThanZeroOrOne_WhenAListEntryHasOne()
        {
            // Arrange
            string displays = "[{\"Index\":5,\"Id\":\"LCD FIVE\",\"Label\":\"FIVE\",\"Format\":{\"Kind\":\"SignedNumber\",\"Min\":-6000,\"Max\":6000,\"Digits\":4},\"BeforeTest\":[{\"Output\":\"N1\",\"State\":2}]}]";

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
            string displays = "[{\"Index\":1,\"Id\":\"LCD ONE\",\"Label\":\"W\",\"Format\":" + format + "}]";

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
            var exception = ParseExpectingFailure(DescriptionJson(displays: "[{\"Index\":1,\"Id\":\"LCD ONE\",\"Label\":\"W\"}]"));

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
            string displays = "[{\"Index\":1,\"Id\":\"LCD ONE\",\"Label\":\"W\",\"Format\":" + format + "}]";
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(displays: displays), LoadShippedSchema(), "device.test.json");

            // Act
            CpFlightMcp737DisplayFormatter.TryFormat(device.FindDisplay(1), text, out string command);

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
            string outputs = "[{\"Id\":\"LAMP\",\"Component\":21,\"Kind\":\"Led\"" + startEntries + "}]";

            // Act
            var output = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(outputs: outputs), LoadShippedSchema(), "device.test.json").FindOutput("LAMP");

            // Assert
            Assert.AreEqual(expectedState, output.StateAfterStart);
            Assert.AreEqual(expectedFirst, output.SendFirst);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenABatteryOutputHasNoStateAfterStart()
        {
            // Arrange
            string outputs = "[{\"Id\":\"BATTERY\",\"Component\":95,\"Kind\":\"Battery\"}]";

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(outputs: outputs));

            // Assert
            StringAssert.Contains(exception.Message, "needs StateAfterStart");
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
            Assert.AreEqual(CpFlightOutputKind.Battery, marked[0].Kind);
            Assert.AreEqual(1, marked[0].StateAfterStart);
            Assert.IsTrue(marked[0].SendFirst);
        }

        #endregion

        #region RewritesDisplay

        private const string MachModeOutput = "[{\"Id\":\"MODE\",\"Component\":55,\"Kind\":\"MachMode\"REWRITES}]";

        [TestMethod]
        public void Parse_ShouldReadRewritesDisplay_WhenTheOutputNamesADisplay()
        {
            // Arrange
            string outputs = MachModeOutput.Replace("REWRITES", ",\"RewritesDisplay\":\"LCD ONE\"");

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(outputs: outputs, displays: DisplayWithColumns), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.AreEqual("LCD ONE", device.FindOutput("MODE").RewritesDisplay);
        }

        [TestMethod]
        [DataRow("", "needs RewritesDisplay")]
        [DataRow(",\"RewritesDisplay\":\"LCD NONE\"", "LCD NONE")]
        public void Parse_ShouldFail_WhenAMachModeOutputNamesNoKnownDisplay(string rewritesEntry, string expectedInMessage)
        {
            // Arrange
            string outputs = MachModeOutput.Replace("REWRITES", rewritesEntry);

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(outputs: outputs, displays: DisplayWithColumns));

            // Assert
            StringAssert.Contains(exception.Message, expectedInMessage);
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
            Assert.AreEqual(CpFlightOutputKind.MachMode, linked[0].Kind);
            Assert.AreEqual(2, device.FindDisplayById(linked[0].RewritesDisplay).DisplayIndex);
        }

        #endregion

        #region Joystick block

        private const string JoystickBlock = "\"Joystick\":{\"InstanceName\":\"CPFlight TEST1\",\"VendorId\":\"0x0403\",\"ProductId\":\"0x6001\"},";
        private const string DisplayWithColumns = "[{\"Index\":1,\"Id\":\"LCD ONE\",\"Label\":\"ONE\",\"Format\":{\"Kind\":\"Degrees\"},\"AxisId\":48,\"Columns\":3}]";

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
            var device = CpFlightDeviceDescriptionLoader.Parse(WithEntries(block, DescriptionJson(displays: DisplayWithColumns)), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.AreEqual("CPFlight TEST1", device.Joystick.InstanceName);
            Assert.AreEqual(0x0403, device.Joystick.VendorId);
            Assert.AreEqual(0x6001, device.Joystick.ProductId);
            Assert.AreEqual(expectedMode, device.Joystick.Mode);
            Assert.AreEqual(48, device.FindDisplay(1).AxisId);
            Assert.AreEqual(3, device.FindDisplay(1).Columns);
        }

        [TestMethod]
        public void Parse_ShouldGiveNoJoystickAndNoInputAxes_WhenTheFileLeavesThemOut()
        {
            // Arrange
            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.IsNull(device.Joystick);
            Assert.IsEmpty(device.InputAxes);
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
            var exception = ParseExpectingFailure(WithEntries(block, DescriptionJson(displays: DisplayWithColumns)));

            // Assert
            StringAssert.Contains(exception.Message, expectedInMessage);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenADisplayHasNoColumnsAndTheFileHasAJoystickBlock()
        {
            // Arrange
            // Act
            var exception = ParseExpectingFailure(WithEntries(JoystickBlock, DescriptionJson()));

            // Assert
            StringAssert.Contains(exception.Message, "LCD ONE");
            StringAssert.Contains(exception.Message, "Columns");
        }

        [TestMethod]
        [DataRow("", true)]
        [DataRow(",\"JoystickByte\":101", false)]
        public void Parse_ShouldFailOnlyWithoutAJoystickByte_WhenAnOutputComponentEqualsADisplayIndex(string byteEntry, bool expectFailure)
        {
            // Arrange
            string outputs = "[{\"Id\":\"WIN\",\"Component\":1,\"Kind\":\"DisplayWindow\"" + byteEntry + "}]";
            string json = WithEntries(JoystickBlock, DescriptionJson(outputs: outputs, displays: DisplayWithColumns));
            string message = string.Empty;

            // Act
            try
            {
                CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), "device.test.json");
            }
            catch (CpFlightDeviceDescriptionException ex)
            {
                message = ex.Message;
            }

            // Assert
            Assert.AreEqual(expectFailure, message.Contains("joystick byte"), message);
            Assert.AreEqual(expectFailure, message.Length > 0, message);
        }

        [TestMethod]
        [DataRow(9, 48, "axis id")]
        [DataRow(1, 54, "which a display uses")]
        [DataRow(9, 56, "AxisId")]
        public void Parse_ShouldFail_WhenAnInputAxisClashesOrIsOutOfRange(int index, int axisId, string expectedInMessage)
        {
            // Arrange
            string axes = "\"InputAxes\":[{\"Index\":" + index + ",\"Label\":\"BANK\",\"AxisId\":" + axisId + "}],";

            // Act
            var exception = ParseExpectingFailure(WithEntries(axes, DescriptionJson(displays: DisplayWithColumns)));

            // Assert
            StringAssert.Contains(exception.Message, expectedInMessage);
        }

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        [DataRow("MCP737PRO")]
        public void FindDisplayIndexByAxisId_ShouldGiveTheSameMessagesAsBefore_WhenAShippedFileIsUsed(string model)
        {
            // Arrange: 48 to 53 are the windows V01 to V06, 54 is the bank angle selector (V09), 55 is not used.
            int[] axisIds = [48, 49, 50, 51, 52, 53, 54, 55];
            int?[] expected = [1, 2, 3, 4, 5, 6, 9, null];
            var device = TestDevices.Load(model);

            // Act
            var displayIndexes = axisIds.Select(device.FindDisplayIndexByAxisId).ToArray();

            // Assert
            CollectionAssert.AreEqual(expected, displayIndexes);
        }

        [TestMethod]
        public void FindDisplayIndexByAxisId_ShouldFollowTheFile_WhenTheAxisIdsHaveAnotherOrder()
        {
            // Arrange
            string displays = DisplayWithColumns.Replace("48", "55");
            string axes = "\"InputAxes\":[{\"Index\":12,\"Label\":\"BANK\",\"AxisId\":48}],";

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(WithEntries(axes, DescriptionJson(displays: displays)), LoadShippedSchema(), "device.test.json");

            // Assert
            Assert.AreEqual(1, device.FindDisplayIndexByAxisId(55));
            Assert.AreEqual(12, device.FindDisplayIndexByAxisId(48));
            Assert.IsNull(device.FindDisplayIndexByAxisId(54));
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenASwitchOffKeyHasAJoystickLabel()
        {
            // Arrange
            string keys = "[{\"Id\":17,\"Label\":\"FD ON\",\"Kind\":\"SwitchOn\"},{\"Id\":18,\"Label\":\"FD OFF\",\"JoystickLabel\":\"FD\",\"Kind\":\"SwitchOff\"}]";

            // Act
            var exception = ParseExpectingFailure(DescriptionJson(keys: keys));

            // Assert
            StringAssert.Contains(exception.Message, "FD OFF");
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
            var json = DescriptionJson(displays: "[{\"Index\":1,\"Id\":\"N1\",\"Label\":\"ONE\",\"Format\":{\"Kind\":\"Degrees\"}}]");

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
                $"docs/cpflight/{pageName}.md is out of date. Replace it with the text CpFlightDeviceDocumentation.ToMarkdown produces for device.{pageName}.json.");
        }

        #endregion
    }
}
