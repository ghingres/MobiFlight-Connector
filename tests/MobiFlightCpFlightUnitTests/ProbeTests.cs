using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests.Mocks;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class ProbeTests
    {
        private ScriptedCpFlightTransport _port;
        private FakeClock _clock;

        [TestInitialize]
        public void Setup()
        {
            _port = new ScriptedCpFlightTransport();
            _clock = new FakeClock();
        }

        private CpFlightProbeResult RunProbe()
            => CpFlightProbe.Run(_port, CpFlightProbe.DefaultTimeout, _clock.Read, span => _clock.AdvanceMs((int)span.TotalMilliseconds));

        [TestMethod]
        public void Run_ShouldRecognizeMcp737el_WhenPanelAnswers()
        {
            // Arrange
            _port.Receive("KCPF", "CPMCP737EL116");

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
            _port.Receive("KCPF", "CPMCP737EL116");

            // Act
            RunProbe();

            // Assert
            CollectionAssert.AreEqual(new[] { "Q001\\0", "K999\\0" }, _port.Written);
            Assert.IsFalse(_port.IsOpen);
        }

        [TestMethod]
        public void Run_ShouldReportOtherModel_WhenAnotherCpFlightPanelAnswers()
        {
            // Arrange
            _port.Receive("KCPF", "CPMCP737PRO3123");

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
            _port.Receive("KCPF", modelLine);

            // Act
            var result = CpFlightProbe.Run(_port, CpFlightProbe.DefaultTimeout, _clock.Read,
                span => _clock.AdvanceMs((int)span.TotalMilliseconds),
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
            _port.Receive("KCPF", "CPMCP737EL116");

            // Act
            var result = CpFlightProbe.Run(_port, CpFlightProbe.DefaultTimeout, _clock.Read,
                span => _clock.AdvanceMs((int)span.TotalMilliseconds),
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
            CollectionAssert.AreEqual(new[] { "Q001\\0", "K999\\0" }, _port.Written);
        }

        [TestMethod]
        public void Run_ShouldReportPortUnavailable_WhenPortIsInUse()
        {
            // Arrange
            _port.ThrowOnOpen = true;

            // Act
            var result = RunProbe();

            // Assert
            Assert.AreEqual(CpFlightProbeOutcome.PortUnavailable, result.Outcome);
            Assert.Contains("denied", result.Message);
        }
    }
}
