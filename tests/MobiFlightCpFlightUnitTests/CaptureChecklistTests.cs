using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Protocol.Tests
{
    [TestClass]
    public class CaptureChecklistTests
    {
        /// <summary>A small device with every kind of control, listed out of order on purpose.</summary>
        private static CpFlightDeviceDescription SmallDevice() => new(
            "TEST1",
            "Test panel",
            keys:
            [
                new CpFlightKeyInfo(30, "ALT HLD", CpFlightKeyKind.Momentary),
                new CpFlightKeyInfo(17, "FD F/O ON", CpFlightKeyKind.SwitchOn),
                new CpFlightKeyInfo(18, "FD F/O OFF", CpFlightKeyKind.SwitchOff),
                new CpFlightKeyInfo(21, "N1", CpFlightKeyKind.Momentary),
                new CpFlightKeyInfo(40, "A/P DISENGAGE (pulled)", CpFlightKeyKind.SwitchOn),
                new CpFlightKeyInfo(41, "A/P DISENGAGE (normal)", CpFlightKeyKind.SwitchOff),
            ],
            outputs: [],
            displays:
            [
                new CpFlightDisplayInfo(3, "LCD HEADING", "HEADING"),
                new CpFlightDisplayInfo(1, "LCD COURSE", "COURSE"),
            ]);

        [TestMethod]
        public void Build_ShouldReturnNothing_WhenTheModelHasNoDeviceFile()
        {
            // Arrange
            // Act
            var steps = CpFlightCaptureChecklist.Build(null);

            // Assert
            Assert.IsEmpty(steps);
        }

        [TestMethod]
        public void Build_ShouldListButtonsThenSwitchesThenKnobs_WhenTheDeviceHasAllThree()
        {
            // Arrange
            var device = SmallDevice();

            // Act
            var steps = CpFlightCaptureChecklist.Build(device);

            // Assert: buttons by key id, switches by key id, windows by index.
            var summary = steps.Select(step => $"{step.Kind} {step.Label}").ToArray();
            CollectionAssert.AreEqual(
                new[]
                {
                    "Button N1",
                    "Button ALT HLD",
                    "Switch FD F/O",
                    "Switch A/P DISENGAGE (pulled)",
                    "Knob COURSE",
                    "Knob HEADING",
                },
                summary);
        }

        [TestMethod]
        public void Build_ShouldGiveOneStepPerSwitch_WhenASwitchHasTwoKeys()
        {
            // Arrange
            var device = SmallDevice();

            // Act
            var steps = CpFlightCaptureChecklist.Build(device);

            // Assert: the "off" keys are not steps of their own.
            Assert.AreEqual(2, steps.Count(step => step.Kind == CpFlightChecklistStepKind.Switch));
            Assert.IsFalse(steps.Any(step => step.Label.Contains("OFF")));
        }

        [TestMethod]
        public void Build_ShouldReturnNothing_WhenTheDeviceHasNoControls()
        {
            // Arrange
            var device = new CpFlightDeviceDescription("EMPTY", "Empty", keys: [], outputs: [], displays: []);

            // Act
            var steps = CpFlightCaptureChecklist.Build(device);

            // Assert
            Assert.IsEmpty(steps);
        }

        [TestMethod]
        [DataRow("FD F/O ON", "FD F/O")]
        [DataRow("a/t arm on", "a/t arm")]
        [DataRow("A/T ARM", "A/T ARM")]
        [DataRow(" ON", "ON")]
        public void Build_ShouldNameTheSwitchWithoutTheOnSuffix_WhenTheLabelEndsWithOn(string onLabel, string expected)
        {
            // Arrange
            var device = new CpFlightDeviceDescription(
                "SW", "Switch panel", [new CpFlightKeyInfo(5, onLabel, CpFlightKeyKind.SwitchOn)], outputs: [], displays: []);

            // Act
            var steps = CpFlightCaptureChecklist.Build(device);

            // Assert
            Assert.AreEqual(expected, steps.Single().Label);
        }
    }
}
