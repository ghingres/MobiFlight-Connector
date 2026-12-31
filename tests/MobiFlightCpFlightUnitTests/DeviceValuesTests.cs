using MobiFlightCpFlight.Tests;
using MobiFlightCpFlight.Values;
using Newtonsoft.Json.Schema;

namespace MobiFlightCpFlight.Protocol.Tests
{
    /// <summary>Tests the optional "Values" section of a device description file and how its offsets reach the offset store.</summary>
    [TestClass]
    public class DeviceValuesTests
    {
        private const string SourceName = "test.cpflight.json";

        private const string Nav1Value = """{ "Id": "NAV1", "Label": "NAV1 active", "Commands": [ "E003502" ], "Kind": "NavFrequency", "AxisId": 48, "Writable": true, "Min": 108, "Max": 117.97 }""";

        private const string Nav2Value = """{ "Id": "NAV2", "Label": "NAV2 active", "Commands": [ "E003522" ], "Kind": "NavFrequency", "AxisId": 49 }""";

        private const string ComValue = """{ "Id": "COM1", "Label": "COM1", "Commands": [ "E0034E2" ], "Kind": "ComFrequency", "AxisId": 48, "Writable": true, "Min": 118, "Max": 136.99 }""";

        private const string AdfValue = """{ "Id": "ADF1", "Label": "ADF1", "Commands": [ "E003562", "E0034C2" ], "Kind": "AdfFrequency", "AxisId": 48, "Writable": true, "Min": 190, "Max": 1750 }""";

        private const string CodeValue = """{ "Id": "CODE", "Label": "CODE", "Commands": [ "E003542" ], "Kind": "TransponderCode", "AxisId": 48, "Writable": true, "Min": 0, "Max": 7777 }""";

        private static JSchema LoadShippedSchema()
            => CpFlightDeviceDescriptionLoader.LoadSchema(Path.Combine(TestDevices.DeviceFolder, CpFlightDeviceDescriptionLoader.SchemaFileName));

        /// <summary>The text of a minimal description file with the given entries in its "Values" section.</summary>
        private static string DescriptionJson(params string[] valueEntries)
            => """{ "Model": "TEST1", "Label": "Test panel", "Keys": [ { "Command": "K010", "Button": 10, "Label": "SPD INTV", "Kind": "Momentary" } ], """
               + """ "Outputs": [ { "Id": "N1", "States": { "0": "L1121", "1": "L0121" } } ], "Displays": [ { "Command": "V01", "Id": "LCD ONE", "Label": "ONE", "Format": { "Kind": "Degrees" } } ], """
               + "\"Values\": [" + string.Join(",", valueEntries) + "] }";

        private static CpFlightDeviceDescription Parse(params string[] valueEntries)
            => CpFlightDeviceDescriptionLoader.Parse(DescriptionJson(valueEntries), LoadShippedSchema(), SourceName);

        private static CpFlightDeviceDescriptionException ParseExpectingFailure(params string[] valueEntries)
            => Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => Parse(valueEntries));

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        [DataRow("MCP737PRO")]
        public void ShippedFiles_ShouldHaveNoValues_WhenLoaded(string model)
        {
            // Act
            var device = TestDevices.Load(model);

            // Assert: the checked-in documentation pages have no Values section, so the shipped files must not add one.
            Assert.IsEmpty(device.Values);
        }

        [TestMethod]
        public void Parse_ShouldReadEveryField_WhenTheFileHasValues()
        {
            // Act
            var device = Parse(Nav1Value, Nav2Value);

            // Assert: 0350 and 0352 are two bytes each and touch without overlapping.
            var value = device.FindValue("NAV1");
            Assert.AreEqual(("NAV1 active", CpFlightValueKind.NavFrequency, 48, true, 108d, 117.97), (value.Label, value.Kind, value.AxisId, value.Writable, value.Min, value.Max));
            Assert.AreEqual(("E003502", 0x0350, 2, CpFlightValueEncoding.Bcd), (value.Command, value.Parts.Single().Offset, value.Parts.Single().Size, value.Parts.Single().Encoding));
            Assert.IsFalse(device.FindValue("NAV2").Writable);
            Assert.AreEqual("NAV2", device.FindValueAt(0x0352, 2).Id);
            Assert.AreEqual("NAV2", device.FindValueByAxisId(49).Id);
            Assert.IsNull(device.FindValueAt(0x0352, 4));
            Assert.IsNull(device.FindValue("NOPE"));
        }

        [TestMethod]
        public void Parse_ShouldReadTheTestValues_WhenTheyCanBeSet()
        {
            // Act
            var device = Parse(CodeValue.Replace("\"Max\": 7777", "\"Max\": 7777, \"TestValues\": [ \"1234\", \"7000\" ]"));

            // Assert
            CollectionAssert.AreEqual(new[] { "1234", "7000" }, device.Values.Single().TestValues.ToArray());
        }

        [TestMethod]
        [DataRow("1238")]
        [DataRow("12000")]
        [DataRow("abc")]
        public void Parse_ShouldFail_WhenATestValueCannotBeSet(string testValue)
        {
            // Act
            var exception = ParseExpectingFailure(CodeValue.Replace("\"Max\": 7777", "\"Max\": 7777, \"TestValues\": [ \"" + testValue + "\" ]"));

            // Assert
            StringAssert.Contains(exception.Message, $"has '{testValue}' in TestValues");
        }

        [TestMethod]
        public void Parse_ShouldGiveNoValues_WhenTheFileHasNoValuesSection()
        {
            // Arrange
            var json = DescriptionJson().Replace(", \"Values\": []", string.Empty);

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, LoadShippedSchema(), SourceName);

            // Assert
            StringAssert.DoesNotMatch(json, new System.Text.RegularExpressions.Regex("Values"));
            Assert.IsEmpty(device.Values);
        }

        [TestMethod]
        [DataRow("E003502", "003502")]
        [DataRow("E003502", "E003503")]
        [DataRow("E003502", "E0035O2")]
        [DataRow("NavFrequency", "Frequency")]
        [DataRow("48", "47")]
        public void Parse_ShouldFail_WhenAFieldOfAValueIsWrong(string right, string wrong)
        {
            // Act
            var failure = ParseExpectingFailure(Nav1Value.Replace(right, wrong));

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        [DataRow("[ \"E003502\" ]", "[ \"E003502\", \"E003562\" ]", "has 2 Commands, but a NavFrequency has 1")]
        [DataRow(", \"Min\": 108, \"Max\": 117.97", "", "needs a Min below its Max")]
        [DataRow("\"Id\": \"NAV1\"", "\"Id\": \"LCD ONE\"", "is also used by an output or a display")]
        [DataRow("\"Id\": \"NAV1\"", "\"Id\": \"N1\"", "is also used by an output or a display")]
        public void Parse_ShouldSayWhatIsWrong_WhenAValueBreaksARule(string right, string wrong, string expectedInMessage)
        {
            // Act
            var failure = ParseExpectingFailure(Nav1Value.Replace(right, wrong));

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), expectedInMessage);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTwoValuesUseOneAxis()
        {
            // Act
            var failure = ParseExpectingFailure(Nav1Value, Nav2Value.Replace("49", "48"));

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "Duplicate axis id 48");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAValueIdIsUsedTwice()
        {
            // Arrange
            var second = Nav2Value.Replace("NAV2", "NAV1");

            // Act
            var failure = ParseExpectingFailure(Nav1Value, second);

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "Duplicate value id NAV1");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTwoValuesOverlap()
        {
            // Act: a 4 byte value at 0350 also covers 0352.
            var failure = ParseExpectingFailure(Nav1Value.Replace("E003502", "E003504"), Nav2Value);

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "overlaps");
        }

        [TestMethod]
        [DataRow(5152, 114.20)]
        [DataRow(2048, 108.00)]
        [DataRow(6039, 117.97)]
        [DataRow(4690, 112.52)]
        public void ValueFormatter_ShouldReadAndWriteTheSameNumber_WhenItIsAnExampleOfCpFlight(int rawValue, double expected)
        {
            // Arrange: the examples of CPFlight's NAV1 and NAV2 command lists.
            var value = Parse(Nav1Value).Values.Single();

            // Act
            var decoded = CpFlightValueFormatter.TryDecode(value, [rawValue], out double number);
            var encoded = CpFlightValueFormatter.TryEncode(value, expected.ToString(System.Globalization.CultureInfo.InvariantCulture), out var commands, out _);

            // Assert
            Assert.IsTrue(decoded);
            Assert.AreEqual(expected, number);
            Assert.IsTrue(encoded);
            Assert.AreEqual($"E003502{rawValue}", commands.Single());
        }

        [TestMethod]
        [DataRow("08994", 123.225)]
        [DataRow("10567", 129.475)]
        [DataRow("13943", 136.775)]
        [DataRow("08485", 121.250)]
        [DataRow("09511", 125.275)]
        [DataRow("13106", 133.325)]
        [DataRow("06144", 118.000)]
        public void ValueFormatter_ShouldPutTheThirdDecimalBack_WhenItIsAComFrequency(string sent, double expected)
        {
            // Arrange: the examples of CPFlight's COM1 and COM2 command lists, and the lowest frequency.
            var value = Parse(ComValue).Values.Single();

            // Act
            var decoded = CpFlightValueFormatter.TryDecode(value, [int.Parse(sent)], out double number);
            var encoded = CpFlightValueFormatter.TryEncode(value, expected.ToString(System.Globalization.CultureInfo.InvariantCulture), out var commands, out double shown);

            // Assert
            Assert.IsTrue(decoded);
            Assert.AreEqual(expected, number);
            Assert.IsTrue(encoded);
            Assert.AreEqual("E0034E2" + sent, commands.Single());
            Assert.AreEqual(expected, shown);
        }

        [TestMethod]
        [DataRow("002", "1057", 421.2)]
        [DataRow("004", "2198", 896.4)]
        [DataRow("263", "0562", 1232.7)]
        [DataRow("002", "1298", 512.2)]
        [DataRow("262", "0037", 1025.6)]
        [DataRow("261", "0297", 1129.5)]
        public void ValueFormatter_ShouldJoinAndSplitTheTwoMessages_WhenItIsAnAdfFrequency(string outerDigits, string middleDigits, double expected)
        {
            // Arrange: the examples of CPFlight's ADF1 and ADF2 command lists.
            var value = Parse(AdfValue).Values.Single();

            // Act
            var decoded = CpFlightValueFormatter.TryDecode(value, [int.Parse(outerDigits), int.Parse(middleDigits)], out double number);
            var encoded = CpFlightValueFormatter.TryEncode(value, expected.ToString(System.Globalization.CultureInfo.InvariantCulture), out var commands, out double shown);

            // Assert
            Assert.IsTrue(decoded);
            Assert.AreEqual(expected, number);
            Assert.IsTrue(encoded);
            CollectionAssert.AreEqual(new[] { "E003562" + outerDigits, "E0034C2" + middleDigits }, commands.ToArray());
            Assert.AreEqual(expected, shown);
        }

        [TestMethod]
        [DataRow(-1, 1057)]
        [DataRow(10, 1057)]
        [DataRow(0xA02, 1057)]
        [DataRow(2, 0x42A)]
        [DataRow(2, 0x1421)]
        public void TryDecode_ShouldFail_WhenTheNumbersAreNoAdfFrequency(int outerDigits, int middleDigits)
        {
            // Act / Assert
            Assert.IsFalse(CpFlightValueFormatter.TryDecode(Parse(AdfValue).Values.Single(), [outerDigits, middleDigits], out _));
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAnAdfFrequencyHasOneCommand()
        {
            // Act
            var failure = ParseExpectingFailure(AdfValue.Replace("\"E003562\", ", string.Empty));

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "has 1 Commands, but a AdfFrequency has 2");
        }

        [TestMethod]
        [DataRow("21556", "5434", 5434)]
        [DataRow("04608", "1200", 1200)]
        [DataRow("12849", "3231", 3231)]
        [DataRow("00033", "0021", 21)]
        [DataRow("00000", "0", 0)]
        public void ValueFormatter_ShouldReadAndWriteTheCode_WhenItIsATransponderCode(string sent, string text, double expected)
        {
            // Arrange: the examples of CPFlight's ATC command list, a code that starts with zeros, and the lowest one.
            var value = Parse(CodeValue).Values.Single();

            // Act
            var decoded = CpFlightValueFormatter.TryDecode(value, [int.Parse(sent)], out double number);
            var encoded = CpFlightValueFormatter.TryEncode(value, text, out var commands, out _);

            // Assert
            Assert.IsTrue(decoded);
            Assert.AreEqual(expected, number);
            Assert.IsTrue(encoded);
            Assert.AreEqual("E003542" + sent, commands.Single());
        }

        [TestMethod]
        [DataRow(-1, "-1")]
        [DataRow(0x1280, "1280")]
        [DataRow(0x9000, "9000")]
        [DataRow(0x120A, "code")]
        [DataRow(0x11200, "11200")]
        public void ValueFormatter_ShouldRefuseTheCode_WhenATransponderCannotHaveIt(int rawValue, string text)
        {
            // Arrange
            var value = Parse(CodeValue).Values.Single();

            // Act / Assert
            Assert.IsFalse(CpFlightValueFormatter.TryDecode(value, [rawValue], out _));
            Assert.IsFalse(CpFlightValueFormatter.TryEncode(value, text, out _, out _));
        }

        [TestMethod]
        [DataRow("118.005", 118.0)]
        [DataRow("132.040", 132.04)]
        public void TryEncode_ShouldSayWhatThePanelStandsOn_WhenTheChannelHasNoRoomInTheMessage(string text, double expected)
        {
            // Act
            CpFlightValueFormatter.TryEncode(Parse(ComValue).Values.Single(), text, out _, out double shown);

            // Assert
            Assert.AreEqual(expected, shown);
        }

        [TestMethod]
        [DataRow(-1)]
        [DataRow(0x142A)]
        [DataRow(0x11420)]
        public void TryDecode_ShouldFail_WhenTheNumberIsNoNavFrequency(int rawValue)
        {
            // Act / Assert
            Assert.IsFalse(CpFlightValueFormatter.TryDecode(Parse(Nav1Value).Values.Single(), [rawValue], out _));
        }

        [TestMethod]
        [DataRow("0")]
        [DataRow("107.95")]
        [DataRow("118.00")]
        [DataRow("114200000")]
        [DataRow("NaN")]
        [DataRow("---")]
        public void TryEncode_ShouldFail_WhenTheTextIsOutsideTheLimits(string text)
        {
            // Act / Assert
            Assert.IsFalse(CpFlightValueFormatter.TryEncode(Parse(Nav1Value).Values.Single(), text, out _, out _));
        }

        [TestMethod]
        public void ToMarkdown_ShouldListTheValues_WhenTheFileHasValues()
        {
            // Act
            var markdown = CpFlightDeviceDocumentation.ToMarkdown(Parse(Nav1Value, Nav2Value));

            // Assert
            StringAssert.Contains(markdown, "\n## Values\n");
            StringAssert.Contains(markdown, "| NAV1 | NAV1 active | E003502 | NavFrequency | 48 | 108.00 to 117.97 |  |");
            StringAssert.Contains(markdown, "| NAV2 | NAV2 active | E003522 | NavFrequency | 49 | no |  |");
        }

        [TestMethod]
        public void ToMarkdown_ShouldHaveNoValuesSection_WhenTheFileHasNoValues()
        {
            // Act
            var markdown = CpFlightDeviceDocumentation.ToMarkdown(TestDevices.Mcp737el());

            // Assert
            StringAssert.DoesNotMatch(markdown, new System.Text.RegularExpressions.Regex("## Values"));
        }

        [TestMethod]
        public void DeclareValuesOf_ShouldDeclareEveryOffset_WhenTheDeviceHasValues()
        {
            // Arrange
            List<string> problems = [];
            var store = new CpFlightOffsetStore(problems.Add);

            // Act
            var accepted = store.DeclareValuesOf(Parse(Nav1Value, Nav2Value));

            // Assert
            Assert.AreEqual(2, accepted);
            Assert.IsTrue(store.IsDeclared(0x0350));
            Assert.IsTrue(store.IsDeclared(0x0352));
            Assert.AreEqual(CpFlightWriteResult.Changed, store.Write(0x0350, 2, 5152));
            Assert.IsEmpty(problems);
        }

        [TestMethod]
        public void DeclareValuesOf_ShouldNameTheFilesAndBlockTheOffset_WhenTwoDevicesDisagree()
        {
            // Arrange: both files declare 0350, but with different sizes.
            List<string> problems = [];
            var store = new CpFlightOffsetStore(problems.Add);
            var second = CpFlightDeviceDescriptionLoader.Parse(
                DescriptionJson(Nav1Value.Replace("E003502", "E003504")).Replace("TEST1", "TEST2"), LoadShippedSchema(), "other.cpflight.json");

            // Act
            store.DeclareValuesOf(Parse(Nav1Value));
            var accepted = store.DeclareValuesOf(second);

            // Assert
            Assert.AreEqual(0, accepted);
            Assert.HasCount(1, problems);
            StringAssert.Contains(problems[0], SourceName);
            StringAssert.Contains(problems[0], "other.cpflight.json");
            Assert.AreEqual(CpFlightWriteResult.Conflicted, store.Write(0x0350, 2, 5152));
        }

        [TestMethod]
        public void DeclareValuesOf_ShouldDeclareNothing_WhenTheDeviceHasNoValues()
        {
            // Arrange
            var store = new CpFlightOffsetStore();

            // Act
            var accepted = store.DeclareValuesOf(TestDevices.Mcp737el());

            // Assert
            Assert.AreEqual(0, accepted);
        }
    }
}
