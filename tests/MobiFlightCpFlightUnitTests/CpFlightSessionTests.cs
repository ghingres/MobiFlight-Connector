using MobiFlightCpFlight.Tests;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests.Mocks;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class CpFlightSessionTests
    {
        private ScriptedCpFlightTransport port;
        private FakeClock clock;
        private CpFlightSession sessionUnderTest;
        private List<CpFlightStateDumpEventArgs> dumps;
        private List<string> keys;
        private List<(string Command, double Value)> values;
        private List<(int Offset, int Size, long Value)> offsetValues;

        [TestInitialize]
        public void Setup()
        {
            port = new ScriptedCpFlightTransport();
            clock = new FakeClock();
            sessionUnderTest = new CpFlightSession(port, clock.Read, device: TestDevices.Mcp737el());
            dumps = new List<CpFlightStateDumpEventArgs>();
            keys = new List<string>();
            values = new List<(string, double)>();
            offsetValues = new List<(int, int, long)>();
            sessionUnderTest.StateDump += (s, e) => dumps.Add(e);
            sessionUnderTest.KeyReceived += (s, e) => keys.Add(e.Command);
            sessionUnderTest.ValueReceived += (s, e) => values.Add((e.Command, e.Value));
            sessionUnderTest.OffsetValueReceived += (s, e) => offsetValues.Add((e.Offset, e.Size, e.Value));
        }

        private void Step(int ms, params string[] messages)
        {
            clock.AdvanceMs(ms);
            if (messages.Length > 0) port.Receive(messages);
            sessionUnderTest.Poll();
        }

        // The startup of a fresh panel (times from the probe runs): identity at once, CHIAVE and MOD485 after ~5.5 s,
        // then the state dump about 2 s later.
        private void PlayFreshStartupUntilManifest()
        {
            sessionUnderTest.Start();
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
            sessionUnderTest.Start();

            // Assert
            Assert.AreEqual(1, port.OpenCount);
            CollectionAssert.AreEqual(new[] { "Q001\\0" }, port.Written);
            Assert.AreEqual(CpFlightSessionState.Starting, sessionUnderTest.State);
        }

        [TestMethod]
        public void Start_ShouldThrowAndStayClosed_WhenPortIsInUse()
        {
            // Arrange
            port.ThrowOnOpen = true;

            // Act
            // Assert
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => sessionUnderTest.Start());
            Assert.AreEqual(CpFlightSessionState.Closed, sessionUnderTest.State);
        }

        [TestMethod]
        public void Start_ShouldThrow_WhenAlreadyStarted()
        {
            // Arrange
            sessionUnderTest.Start();

            // Act
            // Assert
            Assert.ThrowsExactly<InvalidOperationException>(() => sessionUnderTest.Start());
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
            Assert.AreEqual("MCP737EL", sessionUnderTest.Info.Model);
            Assert.AreEqual("116", sessionUnderTest.Info.Firmware);
            Assert.AreEqual("0000000", sessionUnderTest.Info.SerialNumber);
            Assert.AreEqual(CpFlightSessionState.Starting, sessionUnderTest.State);
        }

        [TestMethod]
        public void Poll_ShouldBecomeReadyAtFirstDumpMessage_WhenManifestHasArrived()
        {
            // Arrange
            int ready = 0;
            sessionUnderTest.Ready += (s, e) => ready++;

            // Act
            PlayStartupUntilReady();

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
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
            Assert.AreEqual(CpFlightSessionState.Starting, sessionUnderTest.State);
        }

        [TestMethod]
        public void Poll_ShouldReportSwitchesOnceAndNoKeyEvents_WhenStartupDumpEnds()
        {
            // Arrange
            // Act
            PlayStartupUntilDumpComplete();

            // Assert
            Assert.HasCount(1, dumps);
            Assert.AreEqual(CpFlightDumpKind.Startup, dumps[0].Kind);
            CollectionAssert.AreEquivalent(new[] { "K038", "K041", "K020", "K017" }, dumps[0].SwitchCommands.ToArray());
            Assert.IsEmpty(keys);
        }

        [TestMethod]
        public void Poll_ShouldIgnoreDumpValue_WhenStartupDumpContainsVMessage()
        {
            // Arrange
            // Act
            PlayStartupUntilDumpComplete();

            // Assert
            Assert.IsEmpty(values);
        }

        [TestMethod]
        public void Poll_ShouldReportKeyAndValue_WhenUserActsAfterStartupDump()
        {
            // Arrange
            PlayStartupUntilDumpComplete();

            // Act
            Step(2000, "K032", "V03 090", "V02 .78");

            // Assert
            CollectionAssert.AreEqual(new[] { "K032" }, keys);
            Assert.HasCount(2, values);
            Assert.AreEqual(("V03", 90.0), values[0]);
            Assert.AreEqual("V02", values[1].Command);
            Assert.AreEqual(0.78, values[1].Value, 0.0001);
        }

        [TestMethod]
        public void Poll_ShouldReportEveryMessage_WhenSplitAcrossReads()
        {
            // Arrange
            PlayStartupUntilDumpComplete();

            // Act
            clock.AdvanceMs(2000);
            port.ReceiveRaw("K0");
            sessionUnderTest.Poll();
            port.ReceiveRaw("32\0");
            sessionUnderTest.Poll();

            // Assert
            CollectionAssert.AreEqual(new[] { "K032" }, keys);
        }

        [TestMethod]
        public void Poll_ShouldReadModuleList_WhenManifestListsModules()
        {
            // Arrange
            sessionUnderTest.Start();
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");

            // Act
            Step(50, "MOD485EFI1EFI2NAV1M_NAV1ZZZ9");

            // Assert
            Assert.AreEqual("EFI1EFI2NAV1M_NAV1ZZZ9", sessionUnderTest.Info.Modules);
            CollectionAssert.AreEqual(
                new[] { "EFI1", "EFI2", "M_NAV1" },
                sessionUnderTest.Info.ModuleList.ActiveModules.Select(module => module.Id).ToArray());
            CollectionAssert.AreEqual(new[] { "ZZZ9" }, sessionUnderTest.Info.ModuleList.UnknownIds.ToArray());
        }

        [TestMethod]
        public void Poll_ShouldReadLongModuleList_WhenManifestIsSplitAcrossTwoReads()
        {
            // Arrange
            // A 119 byte MOD485 line, as a large panel chain sends it, arriving in two pieces (as TCP may deliver it).
            var manifest = "MOD485ADF1ADF2ASP1ASP2BRT2BRTINT1CARGOCDU1CDU2COM1COM2EFI1EFI2FIREMIP1M_VHF1M_VHF2NAV1NAV2RADARTRIMWXR2XPNDM_NAV1M_NAV2";
            sessionUnderTest.Start();
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");

            // Act
            clock.AdvanceMs(50);
            port.ReceiveRaw(manifest.Substring(0, 70));
            sessionUnderTest.Poll();
            port.ReceiveRaw(manifest.Substring(70) + "\0");
            sessionUnderTest.Poll();

            // Assert
            Assert.AreEqual(manifest.Substring(6), sessionUnderTest.Info.Modules);
            Assert.HasCount(25, sessionUnderTest.Info.ModuleList.Modules);
            Assert.HasCount(23, sessionUnderTest.Info.ModuleList.ActiveModules);
        }

        [TestMethod]
        public void Poll_ShouldHaveEmptyModuleList_WhenManifestIsEmpty()
        {
            // Arrange
            // Act
            PlayFreshStartupUntilManifest();

            // Assert
            Assert.IsTrue(sessionUnderTest.Info.ModuleList.IsEmpty);
        }

        [TestMethod]
        public void Poll_ShouldMaskSerialNumber_WhenRaisingMessageReceived()
        {
            // Arrange
            List<string> texts = [];
            sessionUnderTest.MessageReceived += (s, text) => texts.Add(text);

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
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
        }

        #endregion

        #region Outputs

        [TestMethod]
        public void Send_ShouldRefuseAndWriteNothing_WhenNotReady()
        {
            // Arrange
            PlayFreshStartupUntilManifest();
            var writesBefore = port.Written.Count;

            // Act
            var sent = sessionUnderTest.Send("L0121");

            // Assert
            Assert.IsFalse(sent);
            Assert.HasCount(writesBefore, port.Written);
        }

        [TestMethod]
        public void Send_ShouldWriteCommandWithoutTerminator_WhenReady()
        {
            // Arrange
            PlayStartupUntilReady();

            // Act
            var led = sessionUnderTest.Send("L0121");
            var display = sessionUnderTest.Send("V03 090");

            // Assert
            Assert.IsTrue(led);
            Assert.IsTrue(display);
            Assert.AreEqual("L0121", port.Written[^2]);
            Assert.AreEqual("V03 090", port.Written[^1]);
        }

        [TestMethod]
        public void Send_ShouldFailSession_WhenWriteThrows()
        {
            // Arrange
            PlayStartupUntilReady();
            int failed = 0;
            sessionUnderTest.Failed += (s, e) => failed++;
            port.ThrowOnWrite = true;

            // Act
            var sent = sessionUnderTest.Send("L0121");

            // Assert
            Assert.IsFalse(sent);
            Assert.AreEqual(CpFlightSessionState.Failed, sessionUnderTest.State);
            Assert.AreEqual(1, failed);
        }

        #endregion

        #region Q001 handling

        [TestMethod]
        public void Poll_ShouldResendQ001Every250ms_WhenNoByteHasArrived()
        {
            // Arrange
            sessionUnderTest.Start();

            // Act
            Step(260);
            Step(260);

            // Assert
            CollectionAssert.AreEqual(new[] { "Q001\\0", "Q001\\0", "Q001\\0" }, port.Written);
        }

        [TestMethod]
        public void Poll_ShouldNotResendQ001_WhenPanelHasAnswered()
        {
            // Arrange
            sessionUnderTest.Start();
            Step(35, "KCPF");

            // Act
            Step(2000);

            // Assert
            CollectionAssert.AreEqual(new[] { "Q001\\0" }, port.Written);
        }

        [TestMethod]
        public void Poll_ShouldSendQ001Once_WhenResendIsSwitchedOff()
        {
            // Arrange
            var session = new CpFlightSession(port, clock.Read, resendQ001: false, device: TestDevices.Mcp737el());
            session.Start();

            // Act
            clock.AdvanceMs(1000);
            session.Poll();

            // Assert
            CollectionAssert.AreEqual(new[] { "Q001\\0" }, port.Written);
        }

        [TestMethod]
        public void Poll_ShouldFail_WhenPanelNeverAnswers()
        {
            // Arrange
            sessionUnderTest.Start();

            // Act
            Step(5100);

            // Assert
            Assert.AreEqual(CpFlightSessionState.Failed, sessionUnderTest.State);
            Assert.Contains("No answer", sessionUnderTest.FailureReason);
        }

        #endregion

        #region Stale session recovery

        [TestMethod]
        public void Poll_ShouldSendK999AndRepeatQ001_WhenStaleMarkerArrivesFirst()
        {
            // Arrange
            sessionUnderTest.Start();

            // Act
            Step(20, "V01 004");
            Step(450);

            // Assert
            Assert.AreEqual(1, sessionUnderTest.Recoveries);
            Assert.AreEqual("K999\\0", port.Written[1]);
            Assert.AreEqual("Q001\\0", port.Written[2]);
        }

        [TestMethod]
        public void Poll_ShouldDiscardRestOfOldSession_WhenStaleMarkerArrivesFirst()
        {
            // Arrange
            sessionUnderTest.Start();

            // Act
            clock.AdvanceMs(20);
            port.Receive("V01 004", "KCPF", "CPMCP737EL116");
            sessionUnderTest.Poll();
            Step(50, "CHIAVE0000000");

            // Assert
            Assert.AreEqual(1, sessionUnderTest.Recoveries);
            Assert.AreEqual(string.Empty, sessionUnderTest.Info.Model);
            Assert.AreEqual(string.Empty, sessionUnderTest.Info.SerialNumber);
        }

        [TestMethod]
        public void Poll_ShouldComplete_WhenPanelAnswersAfterRecovery()
        {
            // Arrange
            sessionUnderTest.Start();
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
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
            Assert.AreEqual("MCP737EL", sessionUnderTest.Info.Model);
            Assert.HasCount(1, dumps);
        }

        [TestMethod]
        public void Poll_ShouldRecover_WhenChiaveArrivesStraightAfterQ001()
        {
            // Arrange
            sessionUnderTest.Start();
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");

            // Act
            Step(45, "CHIAVE0000000");

            // Assert
            Assert.AreEqual(1, sessionUnderTest.Recoveries);
            Assert.AreEqual("K999\\0", port.Written[1]);
        }

        [TestMethod]
        public void Poll_ShouldRecover_WhenManifestNeverArrives()
        {
            // Arrange
            sessionUnderTest.Start();
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");

            // Act
            Step(5000);

            // Assert
            Assert.AreEqual(1, sessionUnderTest.Recoveries);
        }

        [TestMethod]
        public void Poll_ShouldFail_WhenRecoveryDoesNotHelp()
        {
            // Arrange
            sessionUnderTest.Start();
            Step(20, "V01 004");
            Step(400);

            // Act
            Step(8100);

            // Assert
            Assert.AreEqual(CpFlightSessionState.Failed, sessionUnderTest.State);
        }

        [TestMethod]
        public void Poll_ShouldReportDiagnostic_WhenRecovering()
        {
            // Arrange
            List<string> diagnostics = [];
            sessionUnderTest.Diagnostic += (s, text) => diagnostics.Add(text);
            sessionUnderTest.Start();

            // Act
            Step(20, "V01 004");

            // Assert
            Assert.HasCount(1, diagnostics);
        }

        #endregion

        #region Battery restore dump

        private void SendBatteryOnAndPlayRestoreDump(params string[] dump)
        {
            sessionUnderTest.Send("L0195");
            Step(540, dump);
        }

        [TestMethod]
        public void Poll_ShouldCompleteRestoreDump_WhenAllFourSwitchesArrive()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            dumps.Clear();

            // Act
            SendBatteryOnAndPlayRestoreDump("K038", "K041", "K020", "K017");

            // Assert
            Assert.HasCount(1, dumps);
            Assert.AreEqual(CpFlightDumpKind.Restore, dumps[0].Kind);
            CollectionAssert.AreEquivalent(new[] { "K038", "K041", "K020", "K017" }, dumps[0].SwitchCommands.ToArray());
            Assert.IsEmpty(keys);
        }

        [TestMethod]
        public void Poll_ShouldNotCompleteRestoreDump_WhenFirstMessageIsNotYetHere()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            dumps.Clear();

            // Act
            sessionUnderTest.Send("L0195");
            Step(400);

            // Assert
            Assert.IsEmpty(dumps);
        }

        [TestMethod]
        public void Poll_ShouldForwardKnobValue_WhenRestoreDumpStartsWithVMessage()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            dumps.Clear();

            // Act
            SendBatteryOnAndPlayRestoreDump("V03 105", "K038", "K041", "K020", "K017");

            // Assert
            Assert.HasCount(1, values);
            Assert.AreEqual(("V03", 105.0), values[0]);
            Assert.HasCount(1, dumps);
        }

        [TestMethod]
        public void Poll_ShouldCompleteRestoreDump_WhenOnlySomeSwitchesArriveBeforeTimeout()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            dumps.Clear();

            // Act
            SendBatteryOnAndPlayRestoreDump("K038");
            Step(1600);

            // Assert
            Assert.HasCount(1, dumps);
            CollectionAssert.AreEqual(new[] { "K038" }, dumps[0].SwitchCommands.ToArray());
        }

        [TestMethod]
        public void Poll_ShouldCompleteRestoreDumpEmpty_WhenPanelIgnoresBattery()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            dumps.Clear();

            // Act
            sessionUnderTest.Send("L0195");
            Step(1600);

            // Assert
            Assert.HasCount(1, dumps);
            Assert.IsEmpty(dumps[0].SwitchCommands);
        }

        [TestMethod]
        public void Poll_ShouldStillReportMomentaryKey_WhenItArrivesDuringRestoreWindow()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            sessionUnderTest.Send("L0195");

            // Act
            Step(100, "K032");

            // Assert
            CollectionAssert.AreEqual(new[] { "K032" }, keys);
        }

        [TestMethod]
        public void Poll_ShouldCancelRestoreWindow_WhenBatteryIsSwitchedOffAgain()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            dumps.Clear();
            sessionUnderTest.Send("L0195");

            // Act
            sessionUnderTest.Send("L1195");
            Step(2000);

            // Assert
            Assert.IsEmpty(dumps);
        }

        [TestMethod]
        public void Send_ShouldExpectNoRestoreDump_WhenTheDeviceFileHasNoPanelPower()
        {
            // Arrange: the same command, but no output of this model is marked as the power of the panel.
            var el = TestDevices.Mcp737el();
            var device = new CpFlightDeviceDescription("TEST1", "Test panel", el.Keys, [TestDevices.Led("BATTERY", 95)], []);
            sessionUnderTest = new CpFlightSession(port, clock.Read, device: device);
            sessionUnderTest.StateDump += (s, e) => dumps.Add(e);
            PlayStartupUntilDumpComplete();
            dumps.Clear();

            // Act
            SendBatteryOnAndPlayRestoreDump("K038", "K041", "K020", "K017");
            Step(1600);

            // Assert
            Assert.IsEmpty(dumps);
        }

        [TestMethod]
        public void Poll_ShouldReportAKeyThatIsNotAKMessage_WhenTheDeviceFileListsItsText()
        {
            // Arrange
            var device = new CpFlightDeviceDescription("TEST1", "Test panel", [new CpFlightKeyInfo("B001", "WXR", CpFlightKeyKind.Momentary, 1)], [], []);
            sessionUnderTest = new CpFlightSession(port, clock.Read, device: device);
            sessionUnderTest.KeyReceived += (s, e) => keys.Add(e.Command);
            PlayStartupUntilDumpComplete();
            keys.Clear();

            // Act: B002 is not in the file, so it is not a key.
            Step(500, "B001", "B002");

            // Assert
            CollectionAssert.AreEqual(new[] { "B001" }, keys);
        }

        [TestMethod]
        public void Poll_ShouldReportDumpEachTime_WhenBatteryOnIsSentRepeatedly()
        {
            // Arrange
            PlayStartupUntilDumpComplete();
            dumps.Clear();

            // Act
            SendBatteryOnAndPlayRestoreDump("K038", "K041", "K020", "K017");
            SendBatteryOnAndPlayRestoreDump("K038", "K041", "K020", "K017");

            // Assert
            Assert.HasCount(2, dumps);
        }

        [TestMethod]
        public void Poll_ShouldTreatSwitchAsUserAction_WhenItMovesOutsideAnyDump()
        {
            // Arrange
            PlayStartupUntilDumpComplete();

            // Act
            Step(3000, "K019");

            // Assert
            CollectionAssert.AreEqual(new[] { "K019" }, keys);
        }

        #endregion

        #region Stop and failure

        [TestMethod]
        public void Stop_ShouldSendK999AndClosePort_WhenReady()
        {
            // Arrange
            PlayStartupUntilReady();

            // Act
            sessionUnderTest.Stop();

            // Assert
            Assert.AreEqual("K999\\0", port.Written[^1]);
            Assert.IsFalse(port.IsOpen);
            Assert.AreEqual(CpFlightSessionState.Closed, sessionUnderTest.State);
        }

        [TestMethod]
        public void Poll_ShouldFail_WhenPortClosesByItself()
        {
            // Arrange
            PlayStartupUntilReady();
            int failed = 0;
            sessionUnderTest.Failed += (s, e) => failed++;

            // Act
            port.Unplug();
            Step(20);

            // Assert
            Assert.AreEqual(CpFlightSessionState.Failed, sessionUnderTest.State);
            Assert.AreEqual(1, failed);
        }

        [TestMethod]
        public void Start_ShouldRunAgain_WhenPreviousSessionFailed()
        {
            // Arrange
            PlayStartupUntilReady();
            port.Unplug();
            Step(20);

            // Act
            sessionUnderTest.Start();

            // Assert
            Assert.AreEqual(CpFlightSessionState.Starting, sessionUnderTest.State);
            Assert.AreEqual(2, port.OpenCount);
        }

        #endregion

        #region Offset values

        [TestMethod]
        public void Poll_ShouldReportTheOffsetValue_WhenTheSessionIsReady()
        {
            // Arrange
            PlayStartupUntilDumpComplete();

            // Act
            Step(100, "E0035025152", "E0034C41234");

            // Assert
            CollectionAssert.AreEqual(new[] { (0x0350, 2, 5152L), (0x034C, 4, 1234L) }, offsetValues);
        }

        [TestMethod]
        public void Poll_ShouldNotLetAnOffsetValueEndTheStartupDump_WhenItArrivesInsideTheDump()
        {
            // Arrange
            PlayStartupUntilReady();

            // Act
            Step(10, "E0035025152");
            Step(32, "K020", "K017", "V06 359");
            Step(600);

            // Assert: the switch state still reaches the owner as one complete dump.
            Assert.HasCount(1, offsetValues);
            Assert.HasCount(1, dumps);
        }

        [TestMethod]
        public void Poll_ShouldDropTheOffsetValueAndStayStarting_WhenItArrivesBeforeTheFirstDumpMessage()
        {
            // Arrange
            PlayFreshStartupUntilManifest();

            // Act
            Step(100, "E0035025152");

            // Assert: it is neither reported nor taken for the first state-dump message.
            Assert.IsEmpty(offsetValues);
            Assert.AreEqual(CpFlightSessionState.Starting, sessionUnderTest.State);
        }

        [TestMethod]
        public void Poll_ShouldReportNothing_WhenTheOffsetMessageIsMalformed()
        {
            // Arrange
            PlayStartupUntilDumpComplete();

            // Act
            Step(100, "E0035035152", "E0GGGG25152", "E00350");

            // Assert
            Assert.IsEmpty(offsetValues);
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
        }

        [TestMethod]
        public void Poll_ShouldDeliverTheNextMessage_WhenOffsetHandlerThrows()
        {
            // Arrange
            List<string> faults = [];
            sessionUnderTest.HandlerFault += (s, text) => faults.Add(text);
            sessionUnderTest.OffsetValueReceived += (s, e) => throw new InvalidOperationException("handler bug");
            PlayStartupUntilDumpComplete();

            // Act
            Step(100, "E0035025152", "K021");

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
            Assert.HasCount(1, faults);
            StringAssert.Contains(faults[0], "OffsetValueReceived");
            CollectionAssert.Contains(keys, "K021");
        }

        #endregion

        #region Faults in the owner's code

        [TestMethod]
        public void Poll_ShouldKeepSessionReadyAndReportFault_WhenKeyHandlerThrows()
        {
            // Arrange
            List<string> faults = [];
            sessionUnderTest.HandlerFault += (s, text) => faults.Add(text);
            sessionUnderTest.KeyReceived += (s, e) => throw new InvalidOperationException("handler bug");
            PlayStartupUntilDumpComplete();

            // Act
            Step(500, "K021");

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
            Assert.HasCount(1, faults);
            StringAssert.Contains(faults[0], "KeyReceived");
            StringAssert.Contains(faults[0], "handler bug");
            CollectionAssert.Contains(keys, "K021");
        }

        [TestMethod]
        public void Poll_ShouldDeliverTheNextMessage_WhenValueHandlerThrows()
        {
            // Arrange
            sessionUnderTest.ValueReceived += (s, e) => throw new InvalidOperationException("handler bug");
            PlayStartupUntilDumpComplete();

            // Act
            Step(500, "V02 .78", "K021");

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
            CollectionAssert.Contains(keys, "K021");
        }

        [TestMethod]
        public void Poll_ShouldReachReady_WhenReadyHandlerThrows()
        {
            // Arrange
            List<string> faults = [];
            sessionUnderTest.HandlerFault += (s, text) => faults.Add(text);
            sessionUnderTest.Ready += (s, e) => throw new InvalidOperationException("handler bug");

            // Act
            PlayStartupUntilReady();

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
            Assert.HasCount(1, faults);
            StringAssert.Contains(faults[0], "Ready");
        }

        [TestMethod]
        public void Poll_ShouldCompleteTheDump_WhenStateDumpHandlerThrows()
        {
            // Arrange
            sessionUnderTest.StateDump += (s, e) => throw new InvalidOperationException("handler bug");

            // Act
            PlayStartupUntilDumpComplete();

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
            Assert.HasCount(1, dumps);
        }

        [TestMethod]
        public void Poll_ShouldReportFaultOnDiagnostic_WhenNobodyListensToHandlerFault()
        {
            // Arrange
            List<string> notes = [];
            sessionUnderTest.Diagnostic += (s, text) => notes.Add(text);
            sessionUnderTest.Ready += (s, e) => throw new InvalidOperationException("handler bug");

            // Act
            PlayStartupUntilReady();

            // Assert
            Assert.IsTrue(notes.Exists(note => note.Contains("Ready") && note.Contains("handler bug")));
        }

        [TestMethod]
        public void Poll_ShouldNotThrow_WhenTheFaultSubscribersThrowAsWell()
        {
            // Arrange
            sessionUnderTest.HandlerFault += (s, text) => throw new InvalidOperationException("fault subscriber bug");
            sessionUnderTest.Diagnostic += (s, text) => throw new InvalidOperationException("diagnostic subscriber bug");
            sessionUnderTest.Ready += (s, e) => throw new InvalidOperationException("handler bug");

            // Act
            PlayStartupUntilReady();

            // Assert
            Assert.AreEqual(CpFlightSessionState.Ready, sessionUnderTest.State);
        }

        [TestMethod]
        public void Stop_ShouldCloseAndReport_WhenEndCommandCannotBeSent()
        {
            // Arrange
            List<string> notes = [];
            sessionUnderTest.Diagnostic += (s, text) => notes.Add(text);
            PlayStartupUntilReady();
            port.ThrowOnWrite = true;

            // Act
            sessionUnderTest.Stop();

            // Assert
            Assert.AreEqual(CpFlightSessionState.Closed, sessionUnderTest.State);
            Assert.IsFalse(port.IsOpen);
            Assert.IsTrue(notes.Exists(note => note.Contains("end command")));
        }

        #endregion
    }
}
