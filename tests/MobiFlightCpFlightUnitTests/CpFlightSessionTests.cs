using MobiFlightCpFlight.Tests;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests.Mocks;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class CpFlightSessionTests
    {
        private ScriptedCpFlightTransport _port;
        private FakeClock _clock;
        private CpFlightSession _session;
        private List<CpFlightStateDumpEventArgs> _dumps;
        private List<int> _keys;
        private List<(int Display, double Value)> _values;

        [TestInitialize]
        public void Setup()
        {
            _port = new ScriptedCpFlightTransport();
            _clock = new FakeClock();
            _session = new CpFlightSession(_port, _clock.Read, device: TestDevices.Mcp737el());
            _dumps = new List<CpFlightStateDumpEventArgs>();
            _keys = new List<int>();
            _values = new List<(int, double)>();
            _session.StateDump += (s, e) => _dumps.Add(e);
            _session.KeyReceived += (s, e) => _keys.Add(e.KeyId);
            _session.ValueReceived += (s, e) => _values.Add((e.DisplayIndex, e.Value));
        }

        private void Step(int ms, params string[] messages)
        {
            _clock.AdvanceMs(ms);
            if (messages.Length > 0) _port.Receive(messages);
            _session.Poll();
        }

        // The startup of a fresh panel (times from the probe runs): identity at once, CHIAVE and MOD485 after ~5.5 s,
        // then the state dump about 2 s later.
        private void PlayFreshStartupUntilManifest()
        {
            _session.Start();
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
        }

        private void PlayStartupUntilReady()
        {
            PlayFreshStartupUntilManifest();
            Step(1960, "K038", "K041");
        }

        private void PlayStartupUntilDumpComplete()
        {
            PlayStartupUntilReady();
            Step(32, "K020", "K017", "V06 359");
            Step(600);
        }

        #region Start

        [TestMethod]
        public void Start_ShouldOpenPortAndSendQ001WithNul_WhenCalled()
        {
            // Arrange
            // Act
            _session.Start();

            // Assert
            Assert.AreEqual(1, _port.OpenCount);
            CollectionAssert.AreEqual(new[] { "Q001\\0" }, _port.Written);
            Assert.AreEqual(CpFlightSessionState.Starting, _session.State);
        }

        [TestMethod]
        public void Start_ShouldThrowAndStayClosed_WhenPortIsInUse()
        {
            // Arrange
            _port.ThrowOnOpen = true;

            // Act
            // Assert
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => _session.Start());
            Assert.AreEqual(CpFlightSessionState.Closed, _session.State);
        }

        [TestMethod]
        public void Start_ShouldThrow_WhenAlreadyStarted()
        {
            // Arrange
            _session.Start();

            // Act
            // Assert
            Assert.ThrowsExactly<InvalidOperationException>(() => _session.Start());
        }

        #endregion

        #region Startup

        [TestMethod]
        public void Poll_ShouldReadIdentity_WhenPanelStartsFresh()
        {
            // Arrange
            // Act
            PlayFreshStartupUntilManifest();

            // Assert
            Assert.AreEqual("MCP737EL", _session.Info.Model);
            Assert.AreEqual("116", _session.Info.Firmware);
            Assert.AreEqual("0000000", _session.Info.SerialNumber);
            Assert.AreEqual(CpFlightSessionState.Starting, _session.State);
        }

        [TestMethod]
        public void Poll_ShouldBecomeReadyAtFirstDumpMessage_WhenManifestHasArrived()
        {
            // Arrange
            int ready = 0;
            _session.Ready += (s, e) => ready++;

            // Act
            PlayStartupUntilReady();

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, _session.State);
            Assert.AreEqual(1, ready);
        }

        [TestMethod]
        public void Poll_ShouldNotBeReady_WhenOnlyManifestHasArrived()
        {
            // Arrange
            PlayFreshStartupUntilManifest();

            // Act
            Step(1000);

            // Assert
            Assert.AreEqual(CpFlightSessionState.Starting, _session.State);
        }

        [TestMethod]
        public void Poll_ShouldReportSwitchesOnceAndNoKeyEvents_WhenStartupDumpEnds()
        {
            // Arrange
            // Act
            PlayStartupUntilDumpComplete();

            // Assert
            Assert.HasCount(1, _dumps);
            Assert.AreEqual(CpFlightDumpKind.Startup, _dumps[0].Kind);
            CollectionAssert.AreEquivalent(new[] { 38, 41, 20, 17 }, _dumps[0].SwitchKeys.ToArray());
            Assert.IsEmpty(_keys);
        }

        [TestMethod]
        public void Poll_ShouldIgnoreDumpValue_WhenStartupDumpContainsVMessage()
        {
            // Arrange
            // Act
            PlayStartupUntilDumpComplete();

            // Assert
            Assert.IsEmpty(_values);
        }

        [TestMethod]
        public void Poll_ShouldReportKeyAndValue_WhenUserActsAfterStartupDump()
        {
            // Arrange
            PlayStartupUntilDumpComplete();

            // Act
            Step(2000, "K032", "V03 090", "V02 .78");

            // Assert
            CollectionAssert.AreEqual(new[] { 32 }, _keys);
            Assert.HasCount(2, _values);
            Assert.AreEqual((3, 90.0), _values[0]);
            Assert.AreEqual(2, _values[1].Display);
            Assert.AreEqual(0.78, _values[1].Value, 0.0001);
        }

        [TestMethod]
        public void Poll_ShouldReportEveryMessage_WhenSplitAcrossReads()
        {
            // Arrange
            PlayStartupUntilDumpComplete();

            // Act
            _clock.AdvanceMs(2000);
            _port.ReceiveRaw("K0");
            _session.Poll();
            _port.ReceiveRaw("32\0");
            _session.Poll();

            // Assert
            CollectionAssert.AreEqual(new[] { 32 }, _keys);
        }

        [TestMethod]
        public void Poll_ShouldMaskSerialNumber_WhenRaisingMessageReceived()
        {
            // Arrange
            var texts = new List<string>();
            _session.MessageReceived += (s, text) => texts.Add(text);

            // Act
            PlayFreshStartupUntilManifest();

            // Assert
            Assert.Contains("CHIAVE*******", texts);
            Assert.DoesNotContain("CHIAVE0000000", texts);
        }

        [TestMethod]
        public void Poll_ShouldBecomeReady_WhenManifestSeenButNoDumpMessageArrives()
        {
            // Arrange
            PlayFreshStartupUntilManifest();

            // Act
            Step((int)CpFlightSession.DumpWaitTimeout.TotalMilliseconds + 1);

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, _session.State);
        }

        #endregion

        #region Outputs

        [TestMethod]
        public void Send_ShouldRefuseAndWriteNothing_WhenNotReady()
        {
            // Arrange
            PlayFreshStartupUntilManifest();
            var writesBefore = _port.Written.Count;

            // Act
            var sent = _session.SendLed(CpFlightLedAction.On, 21);

            // Assert
            Assert.IsFalse(sent);
            Assert.HasCount(writesBefore, _port.Written);
        }

        [TestMethod]
        public void Send_ShouldWriteCommandWithoutTerminator_WhenReady()
        {
            // Arrange
            PlayStartupUntilReady();

            // Act
            var led = _session.SendLed(CpFlightLedAction.On, 21);
            var display = _session.SendDisplay(3, " 090");

            // Assert
            Assert.IsTrue(led);
            Assert.IsTrue(display);
            Assert.AreEqual("L0121", _port.Written[^2]);
            Assert.AreEqual("V03 090", _port.Written[^1]);
        }

        [TestMethod]
        public void Send_ShouldFailSession_WhenWriteThrows()
        {
            // Arrange
            PlayStartupUntilReady();
            int failed = 0;
            _session.Failed += (s, e) => failed++;
            _port.ThrowOnWrite = true;

            // Act
            var sent = _session.SendLed(CpFlightLedAction.On, 21);

            // Assert
            Assert.IsFalse(sent);
            Assert.AreEqual(CpFlightSessionState.Failed, _session.State);
            Assert.AreEqual(1, failed);
        }

        #endregion

        #region Q001 handling

        [TestMethod]
        public void Poll_ShouldResendQ001Every250ms_WhenNoByteHasArrived()
        {
            // Arrange
            _session.Start();

            // Act
            Step(260);
            Step(260);

            // Assert
            CollectionAssert.AreEqual(new[] { "Q001\\0", "Q001\\0", "Q001\\0" }, _port.Written);
        }

        [TestMethod]
        public void Poll_ShouldNotResendQ001_WhenPanelHasAnswered()
        {
            // Arrange
            _session.Start();
            Step(35, "KCPF");

            // Act
            Step(2000);

            // Assert
            CollectionAssert.AreEqual(new[] { "Q001\\0" }, _port.Written);
        }

        [TestMethod]
        public void Poll_ShouldSendQ001Once_WhenResendIsSwitchedOff()
        {
            // Arrange
            var session = new CpFlightSession(_port, _clock.Read, resendQ001: false, device: TestDevices.Mcp737el());
            session.Start();

            // Act
            _clock.AdvanceMs(1000);
            session.Poll();

            // Assert
            CollectionAssert.AreEqual(new[] { "Q001\\0" }, _port.Written);
        }

        [TestMethod]
        public void Poll_ShouldFail_WhenPanelNeverAnswers()
        {
            // Arrange
            _session.Start();

            // Act
            Step(5100);

            // Assert
            Assert.AreEqual(CpFlightSessionState.Failed, _session.State);
            Assert.Contains("No answer", _session.FailureReason);
        }

        #endregion

        #region Stale session recovery

        [TestMethod]
        public void Poll_ShouldSendK999AndRepeatQ001_WhenStaleMarkerArrivesFirst()
        {
            // Arrange
            _session.Start();

            // Act
            Step(20, "V01 004");
            Step(450);

            // Assert
            Assert.AreEqual(1, _session.Recoveries);
            Assert.AreEqual("K999\\0", _port.Written[1]);
            Assert.AreEqual("Q001\\0", _port.Written[2]);
        }

        [TestMethod]
        public void Poll_ShouldDiscardRestOfOldSession_WhenStaleMarkerArrivesFirst()
        {
            // Arrange
            _session.Start();

            // Act
            _clock.AdvanceMs(20);
            _port.Receive("V01 004", "KCPF", "CPMCP737EL116");
            _session.Poll();
            Step(50, "CHIAVE0000000");

            // Assert
            Assert.AreEqual(1, _session.Recoveries);
            Assert.AreEqual(string.Empty, _session.Info.Model);
            Assert.AreEqual(string.Empty, _session.Info.SerialNumber);
        }

        [TestMethod]
        public void Poll_ShouldComplete_WhenPanelAnswersAfterRecovery()
        {
            // Arrange
            _session.Start();
            Step(20, "V01 004");
            Step(400);
            Step(2000);

            // Act
            Step(30, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
            Step(1960, "K038", "K041", "K020", "K017", "V06 359");
            Step(600);

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, _session.State);
            Assert.AreEqual("MCP737EL", _session.Info.Model);
            Assert.HasCount(1, _dumps);
        }

        [TestMethod]
        public void Poll_ShouldRecover_WhenChiaveArrivesStraightAfterQ001()
        {
            // Arrange
            _session.Start();
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");

            // Act
            Step(45, "CHIAVE0000000");

            // Assert
            Assert.AreEqual(1, _session.Recoveries);
            Assert.AreEqual("K999\\0", _port.Written[1]);
        }

        [TestMethod]
        public void Poll_ShouldRecover_WhenManifestNeverArrives()
        {
            // Arrange
            _session.Start();
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");

            // Act
            Step(5000);

            // Assert
            Assert.AreEqual(1, _session.Recoveries);
        }

        [TestMethod]
        public void Poll_ShouldFail_WhenRecoveryDoesNotHelp()
        {
            // Arrange
            _session.Start();
            Step(20, "V01 004");
            Step(400);

            // Act
            Step(8100);

            // Assert
            Assert.AreEqual(CpFlightSessionState.Failed, _session.State);
        }

        [TestMethod]
        public void Poll_ShouldReportDiagnostic_WhenRecovering()
        {
            // Arrange
            var diagnostics = new List<string>();
            _session.Diagnostic += (s, text) => diagnostics.Add(text);
            _session.Start();

            // Act
            Step(20, "V01 004");

            // Assert
            Assert.HasCount(1, diagnostics);
        }

        #endregion

        #region Battery restore dump

        private void SendBatteryOnAndPlayRestoreDump(params string[] dump)
        {
            _session.SendLed(CpFlightLedAction.On, Mcp737elProtocol.BatteryLed);
            Step(540, dump);
        }

        [TestMethod]
        public void Poll_ShouldCompleteRestoreDump_WhenAllFourSwitchesArrive()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            _dumps.Clear();

            // Act
            SendBatteryOnAndPlayRestoreDump("K038", "K041", "K020", "K017");

            // Assert
            Assert.HasCount(1, _dumps);
            Assert.AreEqual(CpFlightDumpKind.Restore, _dumps[0].Kind);
            CollectionAssert.AreEquivalent(new[] { 38, 41, 20, 17 }, _dumps[0].SwitchKeys.ToArray());
            Assert.IsEmpty(_keys);
        }

        [TestMethod]
        public void Poll_ShouldNotCompleteRestoreDump_WhenFirstMessageIsNotYetHere()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            _dumps.Clear();

            // Act
            _session.SendLed(CpFlightLedAction.On, Mcp737elProtocol.BatteryLed);
            Step(400);

            // Assert
            Assert.IsEmpty(_dumps);
        }

        [TestMethod]
        public void Poll_ShouldForwardKnobValue_WhenRestoreDumpStartsWithVMessage()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            _dumps.Clear();

            // Act
            SendBatteryOnAndPlayRestoreDump("V03 105", "K038", "K041", "K020", "K017");

            // Assert
            Assert.HasCount(1, _values);
            Assert.AreEqual((3, 105.0), _values[0]);
            Assert.HasCount(1, _dumps);
        }

        [TestMethod]
        public void Poll_ShouldCompleteRestoreDump_WhenOnlySomeSwitchesArriveBeforeTimeout()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            _dumps.Clear();

            // Act
            SendBatteryOnAndPlayRestoreDump("K038");
            Step(1600);

            // Assert
            Assert.HasCount(1, _dumps);
            CollectionAssert.AreEqual(new[] { 38 }, _dumps[0].SwitchKeys.ToArray());
        }

        [TestMethod]
        public void Poll_ShouldCompleteRestoreDumpEmpty_WhenPanelIgnoresBattery()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            _dumps.Clear();

            // Act
            _session.SendLed(CpFlightLedAction.On, Mcp737elProtocol.BatteryLed);
            Step(1600);

            // Assert
            Assert.HasCount(1, _dumps);
            Assert.IsEmpty(_dumps[0].SwitchKeys);
        }

        [TestMethod]
        public void Poll_ShouldStillReportMomentaryKey_WhenItArrivesDuringRestoreWindow()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            _session.SendLed(CpFlightLedAction.On, Mcp737elProtocol.BatteryLed);

            // Act
            Step(100, "K032");

            // Assert
            CollectionAssert.AreEqual(new[] { 32 }, _keys);
        }

        [TestMethod]
        public void Poll_ShouldCancelRestoreWindow_WhenBatteryIsSwitchedOffAgain()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            _dumps.Clear();
            _session.SendLed(CpFlightLedAction.On, Mcp737elProtocol.BatteryLed);

            // Act
            _session.SendLed(CpFlightLedAction.Off, Mcp737elProtocol.BatteryLed);
            Step(2000);

            // Assert
            Assert.IsEmpty(_dumps);
        }

        [TestMethod]
        public void Poll_ShouldReportDumpEachTime_WhenBatteryOnIsSentRepeatedly()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            _dumps.Clear();

            // Act
            SendBatteryOnAndPlayRestoreDump("K038", "K041", "K020", "K017");
            SendBatteryOnAndPlayRestoreDump("K038", "K041", "K020", "K017");

            // Assert
            Assert.HasCount(2, _dumps);
        }

        [TestMethod]
        public void Poll_ShouldTreatSwitchAsUserAction_WhenItMovesOutsideAnyDump()
        {
            // Arrange
            PlayStartupUntilDumpComplete();

            // Act
            Step(3000, "K019");

            // Assert
            CollectionAssert.AreEqual(new[] { 19 }, _keys);
        }

        #endregion

        #region Stop and failure

        [TestMethod]
        public void Stop_ShouldSendK999AndClosePort_WhenReady()
        {
            // Arrange
            PlayStartupUntilReady();

            // Act
            _session.Stop();

            // Assert
            Assert.AreEqual("K999\\0", _port.Written[^1]);
            Assert.IsFalse(_port.IsOpen);
            Assert.AreEqual(CpFlightSessionState.Closed, _session.State);
        }

        [TestMethod]
        public void Poll_ShouldFail_WhenPortClosesByItself()
        {
            // Arrange
            PlayStartupUntilReady();
            int failed = 0;
            _session.Failed += (s, e) => failed++;

            // Act
            _port.Unplug();
            Step(20);

            // Assert
            Assert.AreEqual(CpFlightSessionState.Failed, _session.State);
            Assert.AreEqual(1, failed);
        }

        [TestMethod]
        public void Start_ShouldRunAgain_WhenPreviousSessionFailed()
        {
            // Arrange
            PlayStartupUntilReady();
            _port.Unplug();
            Step(20);

            // Act
            _session.Start();

            // Assert
            Assert.AreEqual(CpFlightSessionState.Starting, _session.State);
            Assert.AreEqual(2, _port.OpenCount);
        }

        #endregion
    }
}
