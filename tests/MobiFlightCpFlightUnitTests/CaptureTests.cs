using System.Text;
using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests;
using MobiFlightCpFlight.Tests.Mocks;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class CaptureTests
    {
        private string folder;
        private FakeClock clock;
        private List<string> reports;
        private readonly List<IDisposable> toDispose = [];

        [TestInitialize]
        public void Setup()
        {
            folder = Path.Combine(Path.GetTempPath(), "cpflight-capture-tests-" + Guid.NewGuid().ToString("N"));
            clock = new FakeClock();
            reports = [];
        }

        [TestCleanup]
        public void Cleanup()
        {
            foreach (var item in toDispose) item.Dispose();

            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                if (File.Exists(folder)) File.Delete(folder);
            }
            catch (IOException)
            {
                // A temporary folder that cannot be removed is left for the system to clean up.
            }
        }

        private CpFlightCaptureWriter OpenWriter(long maxBytes = CpFlightCaptureWriter.DefaultMaxBytes)
        {
            var writer = new CpFlightCaptureWriter(folder, clock.Read, reports.Add, maxBytes);
            toDispose.Add(writer);
            Assert.IsTrue(writer.Open("MCP737EL", "serial, 38400 baud", "1.2.3"));
            return writer;
        }

        // The writer lets other programs read the file while it is open, so the tests read it the same way.
        private static string ReadFile(CpFlightCaptureWriter writer)
        {
            using var stream = new FileStream(writer.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

        #region Open

        [TestMethod]
        public void Open_ShouldCreateFolderAndFileWithHeader_WhenFolderIsMissing()
        {
            // Arrange
            // Act
            var writer = OpenWriter();

            // Assert
            Assert.IsTrue(writer.IsActive);
            Assert.IsTrue(File.Exists(writer.FilePath));
            var text = ReadFile(writer);
            StringAssert.Contains(text, "# CPFlight capture, written by MobiFlight 1.2.3");
            StringAssert.Contains(text, "# Model: MCP737EL   Connection: serial, 38400 baud   Started: 2026-10-25 12:00:00Z");
            Assert.HasCount(1, reports);
            StringAssert.Contains(reports[0], Path.GetFileName(writer.FilePath));
            Assert.DoesNotContain(folder, reports[0]);
        }

        [TestMethod]
        public void Open_ShouldNameFileWithModelAndStartTime_WhenOpened()
        {
            // Arrange
            // Act
            var writer = OpenWriter();

            // Assert
            Assert.AreEqual("cpflight-capture_MCP737EL_20261025_120000.log", Path.GetFileName(writer.FilePath));
        }

        /// <summary>A writer in the test folder that is opened for a panel with a name (the OpenWriter helper has none).</summary>
        private CpFlightCaptureWriter OpenNamedWriter(string model, string connection, string panelName)
        {
            var writer = new CpFlightCaptureWriter(folder, clock.Read, reports.Add);
            toDispose.Add(writer);
            Assert.IsTrue(writer.Open(model, connection, "1.0", panelName));
            return writer;
        }

        [TestMethod]
        public void Open_ShouldReportOnlyTheFileName_WhenTheCaptureStarts()
        {
            // Arrange
            // Act
            var writer = OpenWriter();

            // Assert: the program log must not show the folder, which can hold the user's Windows name.
            var started = reports.Single(report => report.Contains("capture started"));
            StringAssert.Contains(started, Path.GetFileName(writer.FilePath));
            Assert.DoesNotContain(folder, started);
        }

        [TestMethod]
        public void Open_ShouldPutThePanelNameInTheFileNameAndHeader_WhenANameIsGiven()
        {
            // Arrange
            // Act
            var writer = OpenNamedWriter("CDU737PRO", "TCP/IP", "CAPT");

            // Assert: two CDUs on TCP/IP differ only by the name the owner gave them.
            Assert.AreEqual("cpflight-capture_CDU737PRO-CAPT_20261025_120000.log", Path.GetFileName(writer.FilePath));
            var text = ReadFile(writer);
            StringAssert.Contains(text, "# Model: CDU737PRO   Connection: TCP/IP");
            StringAssert.Contains(text, "# Panel: CDU737PRO CAPT");
        }

        [TestMethod]
        public void Open_ShouldKeepTwoPanelsOfOneModelApart_WhenTheyStartInTheSameSecond()
        {
            // Arrange
            // Act
            var first = OpenNamedWriter("CDU737PRO", "TCP/IP", "CAPT");
            var second = OpenNamedWriter("CDU737PRO", "TCP/IP", "FO");

            // Assert: each file carries its own panel name and neither gets a "_2" suffix.
            Assert.AreEqual("cpflight-capture_CDU737PRO-CAPT_20261025_120000.log", Path.GetFileName(first.FilePath));
            Assert.AreEqual("cpflight-capture_CDU737PRO-FO_20261025_120000.log", Path.GetFileName(second.FilePath));
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("  ")]
        public void Open_ShouldLeaveTheNameOut_WhenNoPanelNameIsGiven(string panelName)
        {
            // Arrange
            // Act
            var writer = OpenNamedWriter("MCP737EL", "serial, 38400 baud", panelName);

            // Assert
            Assert.AreEqual("cpflight-capture_MCP737EL_20261025_120000.log", Path.GetFileName(writer.FilePath));
            Assert.DoesNotContain("# Panel:", ReadFile(writer));
        }

        [TestMethod]
        public void Open_ShouldNotOverwriteEarlierCapture_WhenOpenedTwiceInTheSameSecond()
        {
            // Arrange
            var first = OpenWriter();

            // Act
            var second = OpenWriter();

            // Assert
            Assert.AreNotEqual(first.FilePath, second.FilePath);
            Assert.AreEqual("cpflight-capture_MCP737EL_20261025_120000_2.log", Path.GetFileName(second.FilePath));
            Assert.IsTrue(File.Exists(first.FilePath));
            Assert.IsTrue(File.Exists(second.FilePath));
        }

        [TestMethod]
        public void Open_ShouldReturnFalseAndReport_WhenFolderCannotBeCreated()
        {
            // Arrange
            // A file with the name of the folder makes it impossible to create the folder.
            File.WriteAllText(folder, "in the way");
            var writer = new CpFlightCaptureWriter(folder, clock.Read, reports.Add);
            toDispose.Add(writer);

            // Act
            var opened = writer.Open("MCP737EL", "serial", "1.0");

            // Assert
            Assert.IsFalse(opened);
            Assert.IsFalse(writer.IsActive);
            Assert.HasCount(1, reports);
            StringAssert.Contains(reports[0], "could not be started");
        }

        [TestMethod]
        public void Open_ShouldStillSucceed_WhenReportCallbackThrows()
        {
            // Arrange
            var writer = new CpFlightCaptureWriter(folder, clock.Read, _ => throw new InvalidOperationException("log failed"));
            toDispose.Add(writer);

            // Act
            var opened = writer.Open("MCP737EL", "serial", "1.0");

            // Assert
            Assert.IsTrue(opened);
            Assert.IsTrue(writer.IsActive);
        }

        [TestMethod]
        public void Open_ShouldKeepModelNameSafeInFileName_WhenModelHasOddCharacters()
        {
            // Arrange
            var writer = new CpFlightCaptureWriter(folder, clock.Read, reports.Add);
            toDispose.Add(writer);

            // Act
            writer.Open("MCP 737/PRO:2", "serial", "1.0");

            // Assert
            Assert.AreEqual("cpflight-capture_MCP-737-PRO-2_20261025_120000.log", Path.GetFileName(writer.FilePath));
        }

        #endregion

        #region Bytes

        [TestMethod]
        public void LogReceived_ShouldWriteDirectionTimeHexAndText_WhenPanelSendsMessage()
        {
            // Arrange
            var writer = OpenWriter();
            clock.AdvanceMs(1250);

            // Act
            writer.LogReceived(Bytes("KCPF\0"), 5);

            // Assert
            StringAssert.Contains(ReadFile(writer), "12:00:01.250 PANEL->HOST 4B-43-50-46-00 |KCPF\\0|");
        }

        [TestMethod]
        public void LogSent_ShouldWriteHostToPanelLine_WhenHostSendsCommand()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.LogSent(Bytes("Q001\0"));

            // Assert
            StringAssert.Contains(ReadFile(writer), "HOST->PANEL 51-30-30-31-00 |Q001\\0|");
        }

        [TestMethod]
        public void LogReceived_ShouldLogOnlyCountBytes_WhenBufferIsLarger()
        {
            // Arrange
            var writer = OpenWriter();
            var buffer = new byte[256];
            Array.Copy(Bytes("K038\0"), buffer, 5);

            // Act
            writer.LogReceived(buffer, 5);

            // Assert
            StringAssert.Contains(ReadFile(writer), "PANEL->HOST 4B-30-33-38-00 |K038\\0|");
        }

        [TestMethod]
        public void LogReceived_ShouldShowBinaryBytesAsDots_WhenBytesAreNotPrintable()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.LogSent([0x45, 0x30, 0x01, 0xFF]);

            // Assert
            StringAssert.Contains(ReadFile(writer), "45-30-01-FF |E0..|");
        }

        [TestMethod]
        public void LogReceived_ShouldMaskSerialNumber_WhenSerialArrivesInOneRead()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.LogReceived(Bytes("CHIAVE1234567\0"), 14);

            // Assert
            var text = ReadFile(writer);
            StringAssert.Contains(text, "|CHIAVE0000000\\0|");
            Assert.DoesNotContain("1234567", text);
            Assert.DoesNotContain("31-32-33-34-35-36-37", text);
        }

        [TestMethod]
        public void LogReceived_ShouldMaskSerialNumber_WhenSerialIsSplitAcrossReads()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.LogReceived(Bytes("CHIA"), 4);
            writer.LogReceived(Bytes("VE12"), 4);
            writer.LogReceived(Bytes("34567\0K038\0"), 11);

            // Assert
            var text = ReadFile(writer);
            Assert.DoesNotContain("1234567", text);
            Assert.DoesNotContain("34567", text);
            Assert.DoesNotContain("33-34-35-36-37", text);
            // The message after the serial number is not touched.
            // The third read holds the end of the serial number and the next message; only the number is masked.
            StringAssert.Contains(text, "30-30-30-30-30-00-4B-30-33-38-00 |00000\\0K038\\0|");
        }

        [TestMethod]
        public void LogReceived_ShouldMaskLettersInSerialNumber_WhenSerialIsNotOnlyDigits()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.LogReceived(Bytes("CHIAVEAB12\0"), 11);

            // Assert
            var text = ReadFile(writer);
            StringAssert.Contains(text, "|CHIAVE0000\\0|");
            Assert.DoesNotContain("AB12", text);
        }

        [TestMethod]
        public void LogReceived_ShouldKeepOtherNumbersIntact_WhenMessageIsNotSerial()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.LogReceived(Bytes("CPMCP737EL116\0V04 123\0"), 22);

            // Assert
            var text = ReadFile(writer);
            StringAssert.Contains(text, "|CPMCP737EL116\\0V04 123\\0|");
        }

        [TestMethod]
        public void LogReceived_ShouldDoNothing_WhenCaptureWasNeverOpened()
        {
            // Arrange
            var writer = new CpFlightCaptureWriter(folder, clock.Read, reports.Add);
            toDispose.Add(writer);

            // Act
            writer.LogReceived(Bytes("KCPF\0"), 5);
            writer.LogSent(Bytes("Q001\0"));
            writer.Mark("note");
            writer.Info("info");

            // Assert
            Assert.IsFalse(writer.IsActive);
            Assert.IsFalse(Directory.Exists(folder));
        }

        #endregion

        #region Marks and info

        [TestMethod]
        public void Mark_ShouldWriteMarkLine_WhenOwnerAddsNote()
        {
            // Arrange
            var writer = OpenWriter();
            clock.AdvanceMs(2000);

            // Act
            writer.Mark("turned the NAV1 standby knob right three clicks");

            // Assert
            StringAssert.Contains(ReadFile(writer), "12:00:02.000 MARK turned the NAV1 standby knob right three clicks");
        }

        [TestMethod]
        public void Mark_ShouldKeepNoteOnOneLine_WhenNoteHasLineBreaks()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.Mark("first\r\nsecond");

            // Assert
            var text = ReadFile(writer);
            StringAssert.Contains(text, "MARK first  second");
        }

        [TestMethod]
        public void Mark_ShouldCutNote_WhenNoteIsLongerThanLimit()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.Mark(new string('x', 1000));

            // Assert
            var markLine = ReadFile(writer).Split('\n').Single(line => line.Contains(" MARK ") && !line.StartsWith('#'));
            StringAssert.Contains(markLine, new string('x', CpFlightCaptureWriter.MaxTextLength));
            Assert.DoesNotContain(new string('x', CpFlightCaptureWriter.MaxTextLength + 1), markLine);
        }

        [TestMethod]
        public void Info_ShouldWriteInfoLine_WhenProgramLearnsSomething()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.Info("Panel ready: model MCP737EL, firmware 116, modules: none.");

            // Assert
            StringAssert.Contains(ReadFile(writer), "INFO Panel ready: model MCP737EL, firmware 116, modules: none.");
        }

        #endregion

        #region Limit and close

        [TestMethod]
        public void Capture_ShouldStopAndReportOnce_WhenSizeLimitIsReached()
        {
            // Arrange
            var writer = OpenWriter(maxBytes: 1500);
            reports.Clear();

            // Act
            for (var i = 0; i < 40; i++) writer.Mark(new string('n', 60));

            // Assert
            Assert.IsFalse(writer.IsActive);
            var text = ReadFile(writer);
            StringAssert.Contains(text, "CAPTURE STOPPED");
            Assert.HasCount(1, reports);
            StringAssert.Contains(reports[0], "size limit");
        }

        [TestMethod]
        public void Capture_ShouldIgnoreLaterLines_WhenSizeLimitWasReached()
        {
            // Arrange
            var writer = OpenWriter(maxBytes: 1500);
            for (var i = 0; i < 40; i++) writer.Mark(new string('n', 60));
            var sizeAtStop = new FileInfo(writer.FilePath).Length;

            // Act
            writer.Mark("after the limit");
            writer.LogReceived(Bytes("KCPF\0"), 5);

            // Assert
            Assert.AreEqual(sizeAtStop, new FileInfo(writer.FilePath).Length);
        }

        [TestMethod]
        public void Dispose_ShouldWriteClosedLineAndBeSafeToRepeat_WhenCaptureEnds()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            writer.Dispose();
            writer.Dispose();
            writer.Mark("too late");

            // Assert
            Assert.IsFalse(writer.IsActive);
            var text = File.ReadAllText(writer.FilePath);
            StringAssert.Contains(text, "INFO capture closed");
            Assert.DoesNotContain("too late", text);
        }

        #endregion

        #region Transport

        // A transport that opens in the background, like the TCP/IP one, for the tests of the wrapper.
        private sealed class FakeAsyncPort : ScriptedBase, ICpFlightAsyncOpen
        {
            public bool FailOpenAsync { get; set; }

            public Task OpenAsync() => FailOpenAsync
                ? Task.FromException(new CpFlightConnectException(CpFlightConnectStage.Connect, "refused"))
                : Task.CompletedTask;
        }

        // The scripted port of the other tests is sealed, so the async variant wraps one.
        private class ScriptedBase : ICpFlightTransport
        {
            private readonly ScriptedCpFlightTransport port = new();

            public bool IsOpen => port.IsOpen;
            public void Open() => port.Open();
            public int Read(byte[] buffer) => port.Read(buffer);
            public void Write(byte[] data) => port.Write(data);
            public void Close() => port.Close();
            public void Dispose() => port.Dispose();
        }

        [TestMethod]
        public void Session_ShouldRunNormallyAndLogBothDirections_WhenTransportIsWrapped()
        {
            // Arrange
            var writer = OpenWriter();
            var port = new ScriptedCpFlightTransport();
            var transport = CpFlightCapturingTransport.Wrap(port, writer);
            using var session = new CpFlightSession(transport, clock.Read, device: TestDevices.Mcp737el());

            // Act
            session.Start();
            clock.AdvanceMs(35);
            port.Receive("KCPF");
            session.Poll();

            // Assert
            CollectionAssert.AreEqual(new[] { "Q001\\0" }, port.Written);
            var text = ReadFile(writer);
            StringAssert.Contains(text, "INFO Connection opened.");
            StringAssert.Contains(text, "HOST->PANEL 51-30-30-31-00 |Q001\\0|");
            StringAssert.Contains(text, "PANEL->HOST 4B-43-50-46-00 |KCPF\\0|");
        }

        [TestMethod]
        public void Wrap_ShouldReturnPlainWrapper_WhenTransportOpensImmediately()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            var transport = CpFlightCapturingTransport.Wrap(new ScriptedCpFlightTransport(), writer);

            // Assert
            Assert.IsNotInstanceOfType<ICpFlightAsyncOpen>(transport);
            Assert.AreSame(writer, ((ICpFlightCaptureSource)transport).Capture);
        }

        [TestMethod]
        public void Wrap_ShouldKeepBackgroundOpen_WhenTransportOpensInBackground()
        {
            // Arrange
            var writer = OpenWriter();

            // Act
            var transport = CpFlightCapturingTransport.Wrap(new FakeAsyncPort(), writer);

            // Assert
            Assert.IsInstanceOfType<ICpFlightAsyncOpen>(transport);
        }

        [TestMethod]
        public async Task OpenAsync_ShouldNoteConnectedInCapture_WhenConnectionSucceeds()
        {
            // Arrange
            var writer = OpenWriter();
            var transport = (ICpFlightAsyncOpen)CpFlightCapturingTransport.Wrap(new FakeAsyncPort(), writer);

            // Act
            await transport.OpenAsync();

            // Assert
            var text = ReadFile(writer);
            StringAssert.Contains(text, "INFO Connecting.");
            StringAssert.Contains(text, "INFO Connected.");
        }

        [TestMethod]
        public async Task OpenAsync_ShouldRethrowAndNoteFailureWithoutMessage_WhenConnectionFails()
        {
            // Arrange
            var writer = OpenWriter();
            var transport = (ICpFlightAsyncOpen)CpFlightCapturingTransport.Wrap(new FakeAsyncPort { FailOpenAsync = true }, writer);

            // Act
            // Assert
            await Assert.ThrowsExactlyAsync<CpFlightConnectException>(() => transport.OpenAsync());
            var text = ReadFile(writer);
            StringAssert.Contains(text, "Connecting failed (CpFlightConnectException).");
            // The message of the exception can name the address, so only its type is written.
            Assert.DoesNotContain("refused", text);
        }

        [TestMethod]
        public void Open_ShouldRethrowAndNoteFailure_WhenPortIsInUse()
        {
            // Arrange
            var writer = OpenWriter();
            var port = new ScriptedCpFlightTransport { ThrowOnOpen = true };
            var transport = CpFlightCapturingTransport.Wrap(port, writer);

            // Act
            // Assert
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => transport.Open());
            StringAssert.Contains(ReadFile(writer), "Opening the connection failed (UnauthorizedAccessException).");
        }

        [TestMethod]
        public void Dispose_ShouldCloseCapture_WhenTransportIsDisposed()
        {
            // Arrange
            var writer = OpenWriter();
            var transport = CpFlightCapturingTransport.Wrap(new ScriptedCpFlightTransport(), writer);

            // Act
            transport.Dispose();

            // Assert
            Assert.IsFalse(writer.IsActive);
        }

        [TestMethod]
        public void Transport_ShouldPassMessagesOfTheInnerTransport_WhenAskedWhyItClosed()
        {
            // Arrange
            var writer = OpenWriter();
            var transport = CpFlightCapturingTransport.Wrap(new ScriptedCpFlightTransport(), writer);

            // Act
            var closed = transport.ClosedMessage;

            // Assert
            Assert.AreEqual("The serial port closed (USB cable unplugged?).", closed);
        }

        #endregion

        #region Endpoint

        [TestMethod]
        public void CaptureTraffic_ShouldBeOffAndNotStored_WhenNothingWasSet()
        {
            // Arrange
            var endpoint = new CpFlightEndpoint { Name = "1", Model = "MCP737EL", Port = "COM5" };

            // Act
            var json = CpFlightEndpointList.Serialize([endpoint]);

            // Assert
            Assert.IsFalse(endpoint.CaptureTraffic);
            Assert.DoesNotContain("CaptureTraffic", json);
        }

        [TestMethod]
        public void CaptureTraffic_ShouldSurviveStoreAndLoad_WhenSwitchedOn()
        {
            // Arrange
            var endpoint = new CpFlightEndpoint { Name = "1", Model = "MCP737EL", Port = "COM5", CaptureTraffic = true };

            // Act
            var loaded = CpFlightEndpointList.Parse(CpFlightEndpointList.Serialize([endpoint]));

            // Assert
            Assert.HasCount(1, loaded);
            Assert.IsTrue(loaded[0].CaptureTraffic);
        }

        [TestMethod]
        public void CaptureTraffic_ShouldBeOff_WhenStoredEntryPredatesTheSetting()
        {
            // Arrange
            var json = "[{\"Name\":\"1\",\"Model\":\"MCP737EL\",\"Type\":\"Serial\",\"Port\":\"COM5\",\"Enabled\":true}]";

            // Act
            var loaded = CpFlightEndpointList.Parse(json);

            // Assert
            Assert.HasCount(1, loaded);
            Assert.IsFalse(loaded[0].CaptureTraffic);
        }

        #endregion
    }
}
