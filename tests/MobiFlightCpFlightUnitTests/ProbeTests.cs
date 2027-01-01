using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests.Mocks;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class ProbeTests
    {
        private ScriptedCpFlightTransport scriptedPort;
        private FakeClock clock;

        [TestInitialize]
        public void Setup()
        {
            scriptedPort = new ScriptedCpFlightTransport();
            clock = new FakeClock();
        }

        private CpFlightProbeResult RunProbe()
            => CpFlightProbe.Run(scriptedPort, CpFlightProbe.DefaultTimeout, clock.Read, span => clock.AdvanceMs((int)span.TotalMilliseconds));

        [TestMethod]
        public void Run_ShouldRecognizeMcp737el_WhenPanelAnswers()
        {
            // Arrange
            scriptedPort.Receive("KCPF", "CPMCP737EL116");

            // Act
            var result = RunProbe();

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.Recognized, result.Outcome);
            Assert.AreEqual("MCP737EL", result.Model);
            Assert.AreEqual("116", result.Firmware);
        }

        [TestMethod]
        public void Run_ShouldSendQ001OnceAndResetPanel_WhenPanelAnswers()
        {
            // Arrange
            scriptedPort.Receive("KCPF", "CPMCP737EL116");

            // Act
            RunProbe();

            // Assert
            CollectionAssert.AreEqual(new[] { "Q001\\0", "K999\\0" }, scriptedPort.Written);
            Assert.IsFalse(scriptedPort.IsOpen);
        }

        [TestMethod]
        public void Run_ShouldReportOtherModel_WhenAnotherCpFlightPanelAnswers()
        {
            // Arrange
            scriptedPort.Receive("KCPF", "CPMCP737PRO3123");

            // Act
            var result = RunProbe();

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.OtherModel, result.Outcome);
        }

        [TestMethod]
        [DataRow("CPMCP737PRO117", "MCP737PRO", "117")]
        [DataRow("CPMCP737NG105", "MCP737NG", "105")]
        public void Run_ShouldRecognizeTheModel_WhenCallerSaysItIsSupported(string modelLine, string expectedModel, string expectedFirmware)
        {
            // Arrange
            scriptedPort.Receive("KCPF", modelLine);

            // Act
            var result = CpFlightProbe.Run(scriptedPort, CpFlightProbe.DefaultTimeout, clock.Read,
                span => clock.AdvanceMs((int)span.TotalMilliseconds),
                isSupportedModel: model => model is "MCP737EL" or "MCP737NG" or "MCP737PRO");

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.Recognized, result.Outcome);
            Assert.AreEqual(expectedModel, result.Model);
            Assert.AreEqual(expectedFirmware, result.Firmware);
        }

        [TestMethod]
        public void Run_ShouldReportOtherModel_WhenCallerSaysTheModelIsNotSupported()
        {
            // Arrange
            scriptedPort.Receive("KCPF", "CPMCP737EL116");

            // Act
            var result = CpFlightProbe.Run(scriptedPort, CpFlightProbe.DefaultTimeout, clock.Read,
                span => clock.AdvanceMs((int)span.TotalMilliseconds),
                isSupportedModel: model => false);

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.OtherModel, result.Outcome);
        }

        [TestMethod]
        public void Run_ShouldReportSilent_WhenNothingAnswers()
        {
            // Arrange
            // Act
            var result = RunProbe();

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.Silent, result.Outcome);
            Assert.AreEqual(1, scriptedPort.OpenCount);
            Assert.AreEqual("K999\\0", scriptedPort.Written[^1]);
            Assert.IsTrue(scriptedPort.Written.SkipLast(1).All(text => text == "Q001\\0"));
            Assert.IsLessThanOrEqualTo(17, scriptedPort.Written.Count);
        }

        [TestMethod]
        public void Run_ShouldRecognizeThePanel_WhenItDropsTheFirstQ001()
        {
            // Arrange: as after MobiFlight's Arduino check, the panel answers only the sixth Q001.
            // Act
            var result = CpFlightProbe.Run(scriptedPort, CpFlightProbe.DefaultTimeout, clock.Read, span =>
            {
                clock.AdvanceMs((int)span.TotalMilliseconds);
                if (scriptedPort.Written.Count == 6) scriptedPort.Receive("KCPF", "CPMCP737EL116");
            });

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.Recognized, result.Outcome);
            Assert.AreEqual("MCP737EL", result.Model);
        }

        [TestMethod]
        public void Run_ShouldResetAndAskAgain_WhenThePanelSendsSwitchPositionsInsteadOfItsModel()
        {
            // Arrange
            scriptedPort.Receive("K037", "K041", "K019", "K018");
            var answered = false;

            // Act
            var result = CpFlightProbe.Run(scriptedPort, CpFlightProbe.DefaultTimeout, clock.Read, span =>
            {
                clock.AdvanceMs((int)span.TotalMilliseconds);
                if (answered || scriptedPort.OpenCount < 2) return;
                answered = true;
                scriptedPort.Receive("KCPF", "CPMCP737EL116");
            });

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.Recognized, result.Outcome);
            CollectionAssert.AreEqual(new[] { "Q001\\0", "K999\\0", "Q001\\0", "K999\\0" }, scriptedPort.Written);
        }

        [TestMethod]
        public void Run_ShouldStopAfterTheLastAttempt_WhenTheDeviceNeverSendsItsModel()
        {
            // Arrange
            // Act
            var result = CpFlightProbe.Run(scriptedPort, CpFlightProbe.DefaultTimeout, clock.Read, span =>
            {
                clock.AdvanceMs((int)span.TotalMilliseconds);
                scriptedPort.Receive("K037");
            });

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.Silent, result.Outcome);
            Assert.AreEqual(CpFlightProbe.MaxAttempts, scriptedPort.OpenCount);
            Assert.Contains("not its model", result.Message);
            Assert.IsFalse(scriptedPort.IsOpen);
        }

        [TestMethod]
        public void Run_ShouldReportPortUnavailable_WhenPortIsInUse()
        {
            // Arrange
            scriptedPort.ThrowOnOpen = true;

            // Act
            var result = RunProbe();

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.PortUnavailable, result.Outcome);
            Assert.Contains("denied", result.Message);
        }

        [TestMethod]
        public void Run_ShouldReportPortUnavailable_WhenOpenThrowsAnUnexpectedException()
        {
            // Arrange
            scriptedPort.OpenError = new ArgumentException("The given port name is not valid.");

            // Act
            var result = RunProbe();

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.PortUnavailable, result.Outcome);
            StringAssert.Contains(result.Message, "ArgumentException");
        }
    }
}
