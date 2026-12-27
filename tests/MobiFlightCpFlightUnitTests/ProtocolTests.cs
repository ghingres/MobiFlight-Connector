using MobiFlightCpFlight.Tests;
using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Protocol.Tests
{
    [TestClass]
    public class ProtocolTests
    {
        #region Parse

        [TestMethod]
        public void Parse_ShouldReturnHello_WhenMessageIsKCPF()
        {
            // Arrange
            // Act
            var message = CpFlightMcp737Protocol.Parse("KCPF");

            // Assert
            Assert.AreEqual(CpFlightMessageKind.Hello, message.Kind);
        }

        [TestMethod]
        public void Parse_ShouldSplitModelAndFirmware_WhenMessageIsModelLine()
        {
            // Arrange
            // Act
            var message = CpFlightMcp737Protocol.Parse("CPMCP737EL116");

            // Assert
            Assert.AreEqual(CpFlightMessageKind.Model, message.Kind);
            Assert.AreEqual("MCP737EL", message.Payload);
            Assert.AreEqual("116", message.Firmware);
        }

        [TestMethod]
        public void Parse_ShouldReturnSerialPayload_WhenMessageIsChiave()
        {
            // Arrange
            // Act
            var message = CpFlightMcp737Protocol.Parse("CHIAVE0000000");

            // Assert
            Assert.AreEqual(CpFlightMessageKind.Serial, message.Kind);
            Assert.AreEqual("0000000", message.Payload);
        }

        [TestMethod]
        [DataRow("MOD485", "")]
        [DataRow("MOD485EFI1EFI2", "EFI1EFI2")]
        public void Parse_ShouldReturnManifestWithModuleList_WhenMessageIsMod485(string line, string modules)
        {
            // Arrange
            // Act
            var message = CpFlightMcp737Protocol.Parse(line);

            // Assert
            Assert.AreEqual(CpFlightMessageKind.Manifest, message.Kind);
            Assert.AreEqual(modules, message.Payload);
        }

        [TestMethod]
        [DataRow("K038", 38)]
        [DataRow("K010", 10)]
        [DataRow("K121", 121)]
        public void Parse_ShouldReturnKeyId_WhenMessageIsKey(string line, int id)
        {
            // Arrange
            // Act
            var message = CpFlightMcp737Protocol.Parse(line);

            // Assert
            Assert.AreEqual(CpFlightMessageKind.Key, message.Kind);
            Assert.AreEqual(id, message.Id);
        }

        [TestMethod]
        [DataRow("V03 090", 3, "090")]
        [DataRow("V02 .78", 2, ".78")]
        [DataRow("V05+1500", 5, "+1500")]
        [DataRow("V0412300", 4, "12300")]
        public void Parse_ShouldReturnDisplayValue_WhenMessageIsKnobReport(string line, int index, string payload)
        {
            // Arrange
            // Act
            var message = CpFlightMcp737Protocol.Parse(line);

            // Assert
            Assert.AreEqual(CpFlightMessageKind.DisplayValue, message.Kind);
            Assert.AreEqual(index, message.Id);
            Assert.AreEqual(payload, message.Payload);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("   ")]
        [DataRow("garbage")]
        [DataRow("K0")]
        public void Parse_ShouldReturnUnknown_WhenMessageIsNotRecognised(string line)
        {
            // Arrange
            // Act
            var message = CpFlightMcp737Protocol.Parse(line);

            // Assert
            Assert.AreEqual(CpFlightMessageKind.Unknown, message.Kind);
        }

        [TestMethod]
        public void Parse_ShouldNotThrow_WhenMessageIsNull()
        {
            // Arrange
            // Act
            var message = CpFlightMcp737Protocol.Parse(null);

            // Assert
            Assert.AreEqual(CpFlightMessageKind.Unknown, message.Kind);
        }

        #endregion

        #region Parse offset messages

        [TestMethod]
        public void Parse_ShouldReadOffsetSizeAndValue_WhenMessageIsAnOffsetMessage()
        {
            // Arrange: NAV1 114.20 is the BCD number 0x1420, which travels as the decimal 5152.
            // Act
            var message = CpFlightMcp737Protocol.Parse("E0035025152");

            // Assert
            Assert.AreEqual(CpFlightMessageKind.OffsetValue, message.Kind);
            Assert.AreEqual(0x0350, message.Offset);
            Assert.AreEqual(2, message.Size);
            Assert.AreEqual(5152L, message.RawValue);
        }

        [TestMethod]
        [DataRow("E0034C20", 0x034C, 2, 0L)]
        [DataRow("E003501255", 0x0350, 1, 255L)]
        [DataRow("E00350412345678", 0x0350, 4, 12345678L)]
        [DataRow("E0031A2-15", 0x031A, 2, -15L)]
        [DataRow("E0031a21", 0x031A, 2, 1L)]
        [DataRow("  E0035025152 \r\n", 0x0350, 2, 5152L)]
        public void Parse_ShouldAcceptTheFormsOfAnOffsetMessage_WhenTheTextIsValid(string text, int offset, int size, long value)
        {
            // Act
            var message = CpFlightMcp737Protocol.Parse(text);

            // Assert
            Assert.AreEqual(CpFlightMessageKind.OffsetValue, message.Kind);
            Assert.AreEqual(offset, message.Offset);
            Assert.AreEqual(size, message.Size);
            Assert.AreEqual(value, message.RawValue);
        }

        [TestMethod]
        [DataRow("E0")]
        [DataRow("E00350")]
        [DataRow("E003503512")]
        [DataRow("E003500512")]
        [DataRow("E0GGGG25152")]
        [DataRow("E0-35025152")]
        [DataRow("E00350212AB")]
        [DataRow("E003502 5152")]
        [DataRow("E0035029999999999999999999999")]
        [DataRow("E1035025152")]
        public void Parse_ShouldReturnUnknown_WhenAnOffsetMessageIsMalformed(string text)
        {
            // Act
            var message = CpFlightMcp737Protocol.Parse(text);

            // Assert
            Assert.AreEqual(CpFlightMessageKind.Unknown, message.Kind);
        }

        #endregion

        #region TryParseDisplayValue

        [TestMethod]
        [DataRow(3, "090", 90.0)]
        [DataRow(2, ".78", 0.78)]
        [DataRow(2, "250", 250.0)]
        [DataRow(5, "+1500", 1500.0)]
        [DataRow(5, "-0050", -50.0)]
        [DataRow(4, "12300", 12300.0)]
        public void TryParseDisplayValue_ShouldReturnValue_WhenPayloadIsNumeric(int index, string payload, double expected)
        {
            // Arrange
            // Act
            var parsed = CpFlightMcp737Protocol.TryParseDisplayValue(index, payload, out double value);

            // Assert
            Assert.IsTrue(parsed);
            Assert.AreEqual(expected, value, 0.0001);
        }

        [TestMethod]
        [DataRow(3, "")]
        [DataRow(3, "abc")]
        [DataRow(2, ".xx")]
        public void TryParseDisplayValue_ShouldReturnFalse_WhenPayloadIsNotNumeric(int index, string payload)
        {
            // Arrange
            // Act
            var parsed = CpFlightMcp737Protocol.TryParseDisplayValue(index, payload, out _);

            // Assert
            Assert.IsFalse(parsed);
        }

        #endregion

        #region Commands

        [TestMethod]
        public void Led_ShouldUseTwoDigitActionAndComponent_WhenBuildingCommand()
        {
            // Arrange
            // Act
            var on = CpFlightMcp737Protocol.Led(CpFlightLedAction.On, 21);
            var off = CpFlightMcp737Protocol.Led(CpFlightLedAction.Off, 21);
            var battery = CpFlightMcp737Protocol.Led(CpFlightLedAction.Off, CpFlightMcp737Protocol.BatteryLed);

            // Assert
            Assert.AreEqual("L0121", on);
            Assert.AreEqual("L1121", off);
            Assert.AreEqual("L1195", battery);
        }

        [TestMethod]
        public void ControlToWire_ShouldAppendNul_WhenSendingQ001()
        {
            // Arrange
            // Act
            var wire = CpFlightMcp737Protocol.ControlToWire(CpFlightMcp737Protocol.QueryCommand);

            // Assert
            CollectionAssert.AreEqual(new byte[] { (byte)'Q', (byte)'0', (byte)'0', (byte)'1', 0 }, wire);
        }

        [TestMethod]
        public void CommandToWire_ShouldNotAppendTerminator_WhenSendingLed()
        {
            // Arrange
            // Act
            var wire = CpFlightMcp737Protocol.CommandToWire("L0121");

            // Assert
            Assert.HasCount(5, wire);
        }

        #endregion

        #region Frame decoder

        [TestMethod]
        public void Feed_ShouldReturnMessages_WhenSeveralArriveInOneRead()
        {
            // Arrange
            var decoder = new CpFlightFrameDecoder();
            var bytes = System.Text.Encoding.ASCII.GetBytes("KCPF\0CPMCP737EL116\0");

            // Act
            var frames = decoder.Feed(bytes, bytes.Length);

            // Assert
            CollectionAssert.AreEqual(new[] { "KCPF", "CPMCP737EL116" }, frames.ToArray());
        }

        [TestMethod]
        public void Feed_ShouldJoinMessage_WhenSplitAcrossReads()
        {
            // Arrange
            var decoder = new CpFlightFrameDecoder();
            var first = System.Text.Encoding.ASCII.GetBytes("K03");
            var second = System.Text.Encoding.ASCII.GetBytes("8\0");

            // Act
            var framesAfterFirst = decoder.Feed(first, first.Length);
            var framesAfterSecond = decoder.Feed(second, second.Length);

            // Assert
            Assert.IsEmpty(framesAfterFirst);
            CollectionAssert.AreEqual(new[] { "K038" }, framesAfterSecond.ToArray());
        }

        [TestMethod]
        public void Feed_ShouldDropOversizedFrame_WhenNoTerminatorWithinLimit()
        {
            // Arrange
            var decoder = new CpFlightFrameDecoder();
            var junk = new byte[CpFlightFrameDecoder.MaxFrame + 10];
            Array.Fill(junk, (byte)'X');
            var good = System.Text.Encoding.ASCII.GetBytes("\0K021\0");

            // Act
            decoder.Feed(junk, junk.Length);
            var frames = decoder.Feed(good, good.Length);

            // Assert
            CollectionAssert.AreEqual(new[] { "K021" }, frames.ToArray());
        }

        [TestMethod]
        public void Feed_ShouldReturnLongManifest_WhenMessageIsLongerThan64Bytes()
        {
            // Arrange
            // The MOD485 line of a large panel chain is about 120 bytes; the earlier limit of 64 dropped it.
            var decoder = new CpFlightFrameDecoder();
            var manifest = "MOD485ADF1ADF2ASP1ASP2BRT2BRTINT1CARGOCDU1CDU2COM1COM2EFI1EFI2FIREMIP1M_VHF1M_VHF2NAV1NAV2RADARTRIMWXR2XPNDM_NAV1M_NAV2";
            var bytes = System.Text.Encoding.ASCII.GetBytes(manifest + "\0");

            // Act
            var frames = decoder.Feed(bytes, bytes.Length);

            // Assert
            Assert.IsTrue(manifest.Length > 64);
            CollectionAssert.AreEqual(new[] { manifest }, frames.ToArray());
        }

        [TestMethod]
        public void Feed_ShouldJoinLongManifest_WhenSplitAcrossTwoReads()
        {
            // Arrange
            var decoder = new CpFlightFrameDecoder();
            var manifest = "MOD485ADF1ADF2ASP1ASP2BRT2BRTINT1CARGOCDU1CDU2COM1COM2EFI1EFI2FIREMIP1M_VHF1M_VHF2NAV1NAV2RADARTRIMWXR2XPNDM_NAV1M_NAV2";
            var first = System.Text.Encoding.ASCII.GetBytes(manifest.Substring(0, 70));
            var second = System.Text.Encoding.ASCII.GetBytes(manifest.Substring(70) + "\0");

            // Act
            var framesAfterFirst = decoder.Feed(first, first.Length);
            var framesAfterSecond = decoder.Feed(second, second.Length);

            // Assert
            Assert.IsEmpty(framesAfterFirst);
            CollectionAssert.AreEqual(new[] { manifest }, framesAfterSecond.ToArray());
        }

        #endregion

        #region Model

        [TestMethod]
        [DataRow(17, 17, true)]
        [DataRow(18, 17, false)]
        [DataRow(19, 19, true)]
        [DataRow(20, 19, false)]
        [DataRow(37, 37, true)]
        [DataRow(38, 37, false)]
        [DataRow(40, 40, true)]
        [DataRow(41, 40, false)]
        public void GetSwitchGroup_ShouldReturnOnKey_WhenKeyBelongsToSwitch(int key, int group, bool isOn)
        {
            // Arrange
            // Act
            var actualGroup = TestDevices.Mcp737el().GetSwitchGroup(key);
            var actualIsOn = TestDevices.Mcp737el().IsSwitchOn(key);

            // Assert
            Assert.AreEqual(group, actualGroup);
            Assert.AreEqual(isOn, actualIsOn);
        }

        [TestMethod]
        [DataRow(10)]
        [DataRow(21)]
        [DataRow(121)]
        [DataRow(99)]
        public void GetSwitchGroup_ShouldReturnMinusOne_WhenKeyIsMomentaryOrUnknown(int key)
        {
            // Arrange
            // Act
            var group = TestDevices.Mcp737el().GetSwitchGroup(key);

            // Assert
            Assert.AreEqual(-1, group);
        }

        #endregion
    }
}
