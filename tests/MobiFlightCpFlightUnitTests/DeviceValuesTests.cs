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

        private const string Nav1Value = """{ "Id": "NAV1 ACTIVE", "Label": "NAV1 active", "Offset": "0350", "Size": 2, "Encoding": "Bcd" }""";

        private const string Adf1Value = """
            { "Id": "ADF1 FREQUENCY", "Label": "ADF1 frequency", "Parts": [
                { "Name": "Main", "Offset": "034C", "Size": 2, "Encoding": "Bcd" },
                { "Name": "Extension", "Offset": "0356", "Size": 2, "Encoding": "Bcd" } ] }
            """;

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
        public void Parse_ShouldReadASingleOffsetValue_WhenTheFileHasOne()
        {
            // Act
            var device = Parse(Nav1Value);

            // Assert
            var value = device.FindValue("NAV1 ACTIVE");
            Assert.IsNotNull(value);
            Assert.AreEqual("NAV1 active", value.Label);
            Assert.IsFalse(value.IsMultiPart);
            Assert.HasCount(1, value.Parts);
            Assert.AreEqual(0x0350, value.Parts[0].Offset);
            Assert.AreEqual(2, value.Parts[0].Size);
            Assert.AreEqual(CpFlightValueEncoding.Bcd, value.Parts[0].Encoding);
            Assert.IsNull(value.Parts[0].Scale);
            Assert.IsNull(device.FindValue("NOPE"));
        }

        [TestMethod]
        public void Parse_ShouldReadAMultiPartValue_WhenTheFileListsParts()
        {
            // Act
            var device = Parse(Adf1Value);

            // Assert
            var value = device.FindValue("ADF1 FREQUENCY");
            Assert.IsNotNull(value);
            Assert.IsTrue(value.IsMultiPart);
            CollectionAssert.AreEqual(new[] { "Main", "Extension" }, value.Parts.Select(part => part.Name).ToArray());
            CollectionAssert.AreEqual(new[] { 0x034C, 0x0356 }, value.Parts.Select(part => part.Offset).ToArray());
        }

        [TestMethod]
        public void Parse_ShouldReadTheScaleAndLowerCaseHex_WhenTheValueIsScaled()
        {
            // Act
            var device = Parse("""{ "Id": "SCALED", "Label": "Scaled", "Offset": "03ab", "Size": 4, "Encoding": "Scaled", "Scale": 0.01 }""");

            // Assert
            var part = device.FindValue("SCALED").Parts[0];
            Assert.AreEqual(0x03AB, part.Offset);
            Assert.AreEqual(0.01, part.Scale);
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
        [DataRow("35")]
        [DataRow("03500")]
        [DataRow("GGGG")]
        public void Parse_ShouldFail_WhenTheOffsetIsNotFourHexDigits(string offset)
        {
            // Act
            var failure = ParseExpectingFailure($$"""{ "Id": "X", "Label": "X", "Offset": "{{offset}}", "Size": 2, "Encoding": "Bcd" }""");

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTheSizeIsNotSupported()
        {
            // Act
            var failure = ParseExpectingFailure("""{ "Id": "X", "Label": "X", "Offset": "0350", "Size": 3, "Encoding": "Bcd" }""");

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTheEncodingIsUnknown()
        {
            // Act
            var failure = ParseExpectingFailure("""{ "Id": "X", "Label": "X", "Offset": "0350", "Size": 2, "Encoding": "Hex" }""");

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAMultiPartValueHasOnlyOnePart()
        {
            // Act
            var failure = ParseExpectingFailure("""{ "Id": "X", "Label": "X", "Parts": [ { "Name": "Main", "Offset": "0350", "Size": 2, "Encoding": "Bcd" } ] }""");

            // Assert
            Assert.IsNotEmpty(failure.Problems);
        }

        [TestMethod]
        public void Parse_ShouldSayWhatIsMissing_WhenAValueHasNeitherAnOffsetNorParts()
        {
            // Act
            var failure = ParseExpectingFailure("""{ "Id": "X", "Label": "X", "Offset": "0350" }""");

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "Value 'X' needs Offset, Size and Encoding, or a list of Parts.");
        }

        [TestMethod]
        public void Parse_ShouldSayWhichFormToUse_WhenAValueHasBothAnOffsetAndParts()
        {
            // Act
            var failure = ParseExpectingFailure("""
                { "Id": "X", "Label": "X", "Offset": "0350", "Size": 2, "Encoding": "Bcd", "Parts": [
                    { "Name": "A", "Offset": "0360", "Size": 2, "Encoding": "Bcd" },
                    { "Name": "B", "Offset": "0362", "Size": 2, "Encoding": "Bcd" } ] }
                """);

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "use one form or the other");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAValueIdIsUsedTwice()
        {
            // Arrange
            var second = Nav1Value.Replace("0350", "0352");

            // Act
            var failure = ParseExpectingFailure(Nav1Value, second);

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "Duplicate value id NAV1 ACTIVE");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenPartNamesRepeatInsideAValue()
        {
            // Arrange
            var repeated = Adf1Value.Replace("Extension", "Main");

            // Act
            var failure = ParseExpectingFailure(repeated);

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "Duplicate part name in value 'ADF1 FREQUENCY' Main");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAScaledValueHasNoScale()
        {
            // Act
            var failure = ParseExpectingFailure("""{ "Id": "X", "Label": "X", "Offset": "0350", "Size": 2, "Encoding": "Scaled" }""");

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "is Scaled, so it needs a Scale");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenAScaleIsGivenForAnotherEncoding()
        {
            // Act
            var failure = ParseExpectingFailure("""{ "Id": "X", "Label": "X", "Offset": "0350", "Size": 2, "Encoding": "Bcd", "Scale": 0.1 }""");

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "only the Scaled encoding uses one");
        }

        [TestMethod]
        public void Parse_ShouldFail_WhenTwoValuesOverlap()
        {
            // Arrange: a 4 byte value at 0350 also covers 0352.
            var wide = """{ "Id": "WIDE", "Label": "Wide", "Offset": "0350", "Size": 4, "Encoding": "Unsigned" }""";
            var inside = """{ "Id": "INSIDE", "Label": "Inside", "Offset": "0352", "Size": 2, "Encoding": "Unsigned" }""";

            // Act
            var failure = ParseExpectingFailure(wide, inside);

            // Assert
            StringAssert.Contains(string.Join(" ", failure.Problems), "overlaps");
        }

        [TestMethod]
        public void Parse_ShouldAccept_WhenTwoValuesSitSideBySide()
        {
            // Arrange: 0350 and 0352 are two bytes each and touch without overlapping.
            var next = Nav1Value.Replace("NAV1 ACTIVE", "NAV2 ACTIVE").Replace("0350", "0352");

            // Act
            var device = Parse(Nav1Value, next);

            // Assert
            Assert.HasCount(2, device.Values);
        }

        [TestMethod]
        public void ToMarkdown_ShouldListTheValuesAndTheirOffsets_WhenTheFileHasValues()
        {
            // Arrange
            var device = Parse(Nav1Value, Adf1Value);

            // Act
            var markdown = CpFlightDeviceDocumentation.ToMarkdown(device);

            // Assert
            StringAssert.Contains(markdown, "\n## Values\n");
            StringAssert.Contains(markdown, "| NAV1 ACTIVE | NAV1 active | 0350, 2 bytes, Bcd |  |");
            StringAssert.Contains(markdown, "| ADF1 FREQUENCY | ADF1 frequency | Main: 034C, 2 bytes, Bcd; Extension: 0356, 2 bytes, Bcd |  |");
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
        public void DeclareValuesOf_ShouldDeclareEveryOffsetOfEveryPart_WhenTheDeviceHasValues()
        {
            // Arrange
            List<string> problems = [];
            var store = new CpFlightOffsetStore(problems.Add);
            var device = Parse(Nav1Value, Adf1Value);

            // Act
            var accepted = store.DeclareValuesOf(device);

            // Assert
            Assert.AreEqual(3, accepted);
            Assert.IsTrue(store.IsDeclared(0x0350));
            Assert.IsTrue(store.IsDeclared(0x034C));
            Assert.IsTrue(store.IsDeclared(0x0356));
            Assert.AreEqual(CpFlightWriteResult.Changed, store.Write(0x0350, 2, 5152));
            Assert.IsEmpty(problems);
        }

        [TestMethod]
        public void DeclareValuesOf_ShouldNameTheFilesAndBlockTheOffset_WhenTwoDevicesDisagree()
        {
            // Arrange: both files declare 0350, but with different sizes.
            List<string> problems = [];
            var store = new CpFlightOffsetStore(problems.Add);
            var first = Parse(Nav1Value);
            var second = CpFlightDeviceDescriptionLoader.Parse(
                DescriptionJson(Nav1Value.Replace("\"Size\": 2", "\"Size\": 4")).Replace("TEST1", "TEST2"), LoadShippedSchema(), "other.cpflight.json");

            // Act
            store.DeclareValuesOf(first);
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
