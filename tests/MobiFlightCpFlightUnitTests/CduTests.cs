using MobiFlightCpFlight.Tests;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Schema;
using System.Text;

namespace MobiFlightCpFlight.Protocol.Tests
{
    [TestClass]
    public class CduTests
    {
        private const string Model = "CDU737PRO";
        private const string DeviceFile = "device.cdu737pro.json";

        // The schema library allows a limited number of loads and checks for each run, so the tests share one schema.
        private static readonly Lazy<JSchema> Schema = new(() => CpFlightDeviceDescriptionLoader.LoadSchema(Path.Combine(TestDevices.DeviceFolder, CpFlightDeviceDescriptionLoader.SchemaFileName)));

        private static CpFlightCduInfo Cdu => TestDevices.Load(Model).Cdu;

        private static string ReadShipped(string fileName) => File.ReadAllText(Path.Combine(TestDevices.DeviceFolder, fileName));

        /// <summary>A page with the given cells from the first one on; the rest is empty.</summary>
        private static CpFlightCduPage Page(int firstCell, params object[][] cells)
        {
            var data = Enumerable.Range(0, CpFlightCduPage.Rows * CpFlightCduPage.Columns).Select(_ => new JArray()).ToArray();
            for (var i = 0; i < cells.Length; i++) data[firstCell + i] = new JArray(cells[i]);
            Assert.IsTrue(CpFlightCduPage.TryParse(new JObject { ["Target"] = "Display", ["Data"] = new JArray(data) }.ToString(), out var page, out var error), error);
            return page;
        }

        /// <summary>The message of the scratchpad (row 14) for the given cells.</summary>
        private static string Scratchpad(CpFlightCduFrameBuilder builder, params object[][] cells)
            => builder.BuildArea(Cdu.Screen.Areas[1], Page(13 * CpFlightCduPage.Columns, cells));

        private static string Padded(string text, int visibleCharacters) => "!Wr14@b@w" + text + new string(' ', CpFlightCduPage.Columns - visibleCharacters) + "^";

        #region Shipped file

        [TestMethod]
        public void ShippedFile_ShouldGiveEachSideItsKeysAndFeed_WhenLoaded()
        {
            // Act
            var captain = TestDevices.Load(Model, "CAPT");
            var firstOfficer = TestDevices.Load(Model, "FO");

            // Assert: the feeds are the paths of MobiFlight's aircraft scripts.
            Assert.IsNotNull(captain.FindKey("pLK11"));
            Assert.IsNull(captain.FindKey("pLK12"));
            Assert.IsNotNull(firstOfficer.FindKey("pLK12"));
            Assert.AreEqual("/winwing/cdu-captain", captain.Cdu.Side.PageFeed);
            Assert.AreEqual("/winwing/cdu-co-pilot", firstOfficer.Cdu.Side.PageFeed);
            Assert.AreEqual("CPFlight CDU737PRO CAPT", captain.Joystick.InstanceName);
            Assert.AreEqual("CPFlight CDU737PRO F/O", firstOfficer.Joystick.InstanceName);
        }

        [TestMethod]
        public void ShippedFile_ShouldHaveTheKeysOfTheChainedCdu_WhenCompared()
        {
            // Arrange
            var chained = CpFlightModuleDeviceCatalog.LoadFolder(TestDevices.DeviceFolder, []).Single(module => module.Module.Id == "CDU1").Device;

            // Act
            var keys = TestDevices.Load(Model, "CAPT").Keys;

            // Assert
            CollectionAssert.AreEqual(chained.Keys.Select(key => (key.Command, key.ReleaseCommand, key.Button, key.Label)).ToList(),
                keys.Select(key => (key.Command, key.ReleaseCommand, key.Button, key.Label)).ToList());
        }

        [TestMethod]
        public void ShippedCatalog_ShouldUseTheCduProtocolExactlyForDevicesWithAScreen_WhenCompared()
        {
            // Arrange
            List<string> problems = [];
            var families = CpFlightFamilyCatalog.LoadFolder(TestDevices.DeviceFolder, problems);

            // Act / Assert
            foreach (var (protocol, model) in families.SelectMany(family => family.Models.Select(entry => (family.Protocol, entry.Model))))
            {
                Assert.AreEqual(TestDevices.Load(model).Cdu is not null, protocol == CpFlightFamilyInfo.CduAsciiProtocol, model);
            }
        }

        #endregion

        #region Loader

        [TestMethod]
        public void ParseModel_ShouldFail_WhenTheKeysFileIsMissing()
        {
            // Act
            var failure = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => CpFlightDeviceDescriptionLoader.ParseModel(
                ReadShipped(DeviceFile), Schema.Value, DeviceFile, _ => throw new FileNotFoundException("not there")));

            // Assert
            Assert.Contains("cannot be read", failure.Message);
        }

        [TestMethod]
        [DataRow("../device.cdu.json", "same folder")]
        [DataRow("C:\\device.cdu.json", "same folder")]
        [DataRow("device.cdu737pro.json", "no Keys of its own")]
        public void ParseModel_ShouldFail_WhenKeysFromCannotBeUsed(string keysFrom, string expectedProblem)
        {
            // Arrange
            var file = JObject.Parse(ReadShipped(DeviceFile));
            file["KeysFrom"] = keysFrom;

            // Act
            var failure = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => CpFlightDeviceDescriptionLoader.ParseModel(
                file.ToString(), Schema.Value, DeviceFile, ReadShipped));

            // Assert
            Assert.Contains(expectedProblem, failure.Message);
        }

        // One change of the shipped file each: the path of the entry, its new JSON value and a part of the expected problem.
        [TestMethod]
        [DataRow("Keys", "[]", "both Keys and KeysFrom")]
        [DataRow("Sides[1].Id", "'capt'", "same Id")]
        [DataRow("Screen.Areas[1].FirstRow", "13", "rows 1 to 14 exactly once")]
        [DataRow("Screen.Areas[0].LastRow", "12", "rows 1 to 14 exactly once")]
        [DataRow("Screen.Sizes[1].MobiFlight", "0", "every size")]
        [DataRow("Screen.Colours[9].MobiFlight", "'w'", "every colour")]
        [DataRow("Screen.Colours[1].Send", "'g'", "must not start with a letter")]
        [DataRow("Screen.UnknownColour", "'@x'", "UnknownColour")]
        [DataRow("Screen.UnknownCharacter", "'@'", "UnknownCharacter")]
        [DataRow("Screen.Characters[1].MobiFlight", "'°'", "2 times")]
        [DataRow("Screen.Characters[1].Send", "'☐'", "above U+00FF")]
        [DataRow("Screen.RowStart", "'!@b'", "starts or ends a message")]
        [DataRow("Lamps.Command", "'StLD'", "must contain [Lamps]")]
        [DataRow("Lamps.On", "'0'", "are the same")]
        [DataRow("Lamps.Positions[2].Position", "9", "without a gap")]
        [DataRow("Lamps.Positions[2].Id", "'EXEC LED'", "Duplicate output id")]
        [DataRow("Messages.IgnoreReceived", "'p'", "IgnoreReceived")]
        public void ParseModel_ShouldReportTheProblem_WhenAnEntryIsWrong(string path, string value, string expectedProblem)
        {
            // Arrange
            var file = JObject.Parse(ReadShipped(DeviceFile));
            if (path == "Keys") file[path] = JToken.Parse(value);
            else file.SelectToken(path).Replace(JToken.Parse(value));

            // Act
            var failure = Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => CpFlightDeviceDescriptionLoader.ParseModel(
                file.ToString(), Schema.Value, DeviceFile, ReadShipped));

            // Assert
            Assert.Contains(expectedProblem, failure.Message);
        }

        [TestMethod]
        [DataRow("Screen")]
        [DataRow("Lamps")]
        [DataRow("Messages")]
        [DataRow("KeysFrom")]
        public void ParseModel_ShouldFail_WhenABlockOfTheCduIsMissing(string block)
        {
            // Arrange
            var file = JObject.Parse(ReadShipped(DeviceFile));
            file.Remove(block);

            // Act / Assert
            Assert.ThrowsExactly<CpFlightDeviceDescriptionException>(() => CpFlightDeviceDescriptionLoader.ParseModel(
                file.ToString(), Schema.Value, DeviceFile, ReadShipped));
        }

        #endregion

        #region Page

        [TestMethod]
        [DataRow("")]
        [DataRow("{ not json")]
        [DataRow("{\"Target\":\"Font\"}")]
        [DataRow("{\"Data\":[[\"A\",\"w\",\"big\"]]}")]
        public void TryParse_ShouldReturnFalseWithAReason_WhenTheTextIsNotAPage(string json)
        {
            // Act
            var parsed = CpFlightCduPage.TryParse(json, out var page, out var error);

            // Assert
            Assert.IsFalse(parsed);
            Assert.IsNull(page);
            Assert.AreNotEqual(string.Empty, error);
        }

        [TestMethod]
        public void TryParse_ShouldFillInWhatIsMissing_WhenCellsAreShortOrTooMany()
        {
            // Arrange
            var cells = string.Join(",", Enumerable.Repeat("[\"A\"]", 400));

            // Act
            Assert.IsTrue(CpFlightCduPage.TryParse($"{{\"Data\":[{cells}]}}", out var full, out _));
            Assert.IsTrue(CpFlightCduPage.TryParse("{\"Data\":[[\"B\",\"g\",1]]}", out var one, out _));

            // Assert
            Assert.AreEqual(new CpFlightCduCell('A', 'w', 0), full.Row(14)[23]);
            Assert.AreEqual(new CpFlightCduCell('B', 'g', 1), one.Row(1)[0]);
            Assert.AreEqual(new CpFlightCduCell(' ', 'w', 0), one.Row(1)[1]);
        }

        #endregion

        #region Frames

        [TestMethod]
        public void BuildArea_ShouldSendEveryRowWithItsStart_WhenThePageIsBlank()
        {
            // Arrange
            var row = "@b@w" + new string(' ', CpFlightCduPage.Columns);

            // Act
            var message = new CpFlightCduFrameBuilder(Cdu).BuildArea(Cdu.Screen.Areas[0], CpFlightCduPage.Blank);

            // Assert
            Assert.AreEqual("!Wr01" + string.Concat(Enumerable.Repeat(row, 13)) + "^", message);
        }

        [TestMethod]
        public void BuildArea_ShouldSendACodeOnlyWhereItChanges_WhenSizeAndColourDiffer()
        {
            // Act
            var message = Scratchpad(new CpFlightCduFrameBuilder(Cdu), ["A", "w", 0], ["B", "g", 0], ["C", "g", 1], [], ["D", "g", 1], ["E", "w", 0]);

            // Assert
            Assert.AreEqual(Padded("A@gB@sC D@b@wE", 6), message);
        }

        [TestMethod]
        public void BuildArea_ShouldSendTheByteOfTheFile_WhenACharacterIsListed()
        {
            // Act
            var message = Scratchpad(new CpFlightCduFrameBuilder(Cdu), ["°", "w", 0], ["☐", "w", 0], ["←", "w", 0], ["→", "w", 0], ["↑", "w", 0], ["↓", "w", 0]);

            // Assert
            CollectionAssert.AreEqual(new byte[] { 0xB0, 0x08, 0xA1, 0xA2, 0xA3, 0xA4 }, CpFlightCduFrameBuilder.ToBytes(message).Skip("!Wr14@b@w".Length).Take(6).ToArray());
        }

        [TestMethod]
        public void ShippedFile_ShouldSayThatAColourIsNotKnown_WhenItIsSentAsWhite()
        {
            // Arrange
            var colours = (JArray)JObject.Parse(File.ReadAllText(Path.Combine(TestDevices.DeviceFolder, "device.cdu737pro.json")))["Screen"]["Colours"];

            // Act: the notes are how a maintainer finds what still has to be confirmed.
            var withoutNote = colours.Where(colour => (string)colour["Send"] == "@w" && (string)colour["MobiFlight"] != "w" && !((string)colour["$comment"] ?? "").Contains("NOT KNOWN"));

            // Assert
            Assert.IsEmpty(withoutNote);
        }

        [TestMethod]
        public void BuildArea_ShouldReplaceAndReportOnce_WhenACharacterOrColourCannotBeSent()
        {
            // Arrange
            List<string> reported = [];
            var builder = new CpFlightCduFrameBuilder(Cdu);
            builder.UnknownFound += (_, text) => reported.Add(text);

            // Act
            var first = Scratchpad(builder, ["@", "w", 0], ["!", "w", 0], ["^", "w", 0], ["Δ", "w", 0], ["A", "z", 0]);
            Scratchpad(builder, ["@", "w", 0], ["A", "z", 0]);

            // Assert
            Assert.AreEqual(Padded("    A", 5), first);
            Assert.HasCount(5, reported);
        }

        [TestMethod]
        public void BuildLamps_ShouldGiveEveryLampItsPlace_WhenSomeAreOn()
        {
            // Act
            var message = new CpFlightCduFrameBuilder(Cdu).BuildLamps(lamp => lamp.Id is "EXEC LED" or "MSG LED");

            // Assert
            Assert.AreEqual("!StLD1001000^", message);
        }

        [TestMethod]
        public void BuildConnectMessages_ShouldWrapTheMessagesOfTheFile_WhenCalled()
        {
            // Act / Assert
            CollectionAssert.AreEqual(new[] { "!KbLt50^" }, new CpFlightCduFrameBuilder(Cdu).BuildConnectMessages().ToArray());
        }

        #endregion

        #region Keys

        private static CpFlightCduKeyDecoder Decoder()
            => new(new[] { "CAPT", "FO" }.SelectMany(side => TestDevices.Load(Model, side).Keys).SelectMany(key => new[] { key.Command, key.ReleaseCommand }), Cdu.Messages.IgnoreReceived);

        private static string Decode(CpFlightCduKeyDecoder decoder, params string[] chunks)
            => string.Join("|", chunks.SelectMany(chunk => decoder.Decode(Encoding.Latin1.GetBytes(chunk), chunk.Length)).Select(found => (found.IsKey ? string.Empty : "?") + found.Text));

        [TestMethod]
        [DataRow("pLK11", "pLK11")]
        [DataRow("!pLK11^!rLK11^", "pLK11|rLK11")]
        [DataRow("pA  1\0rA  1\0", "pA  1|rA  1")]
        [DataRow("pA  2\r\n", "pA  2")]
        [DataRow("!Hello^pLK11", "?Hello|pLK11")]
        [DataRow("pXYpLK11", "?pXY|pLK11")]
        public void Decode_ShouldFindTheKeys_WhateverIsAroundThem(string received, string expected)
        {
            // Act / Assert
            Assert.AreEqual(expected, Decode(Decoder(), received));
        }

        [TestMethod]
        public void Decode_ShouldJoinTheParts_WhenAKeyArrivesInPieces()
        {
            // Act / Assert
            Assert.AreEqual("pF101|rF101", Decode(Decoder(), "!p", "F1", "01^!rF", "101^"));
        }

        [TestMethod]
        public void Reset_ShouldForgetTheUnfinishedKey_WhenTheConnectionIsNew()
        {
            // Arrange
            var decoder = Decoder();
            Decode(decoder, "pLK");

            // Act
            decoder.Reset();

            // Assert
            Assert.AreEqual("rLK11", Decode(decoder, "rLK11"));
        }

        #endregion
    }
}
