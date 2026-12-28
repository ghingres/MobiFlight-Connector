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
                new CpFlightKeyInfo("K030", "ALT HLD", CpFlightKeyKind.Momentary, 30),
                new CpFlightKeyInfo("K017", "FD F/O ON", CpFlightKeyKind.SwitchOn, 17, "FD F/O"),
                new CpFlightKeyInfo("K018", "FD F/O OFF", CpFlightKeyKind.SwitchOff, groupLabel: "FD F/O"),
                new CpFlightKeyInfo("K021", "N1", CpFlightKeyKind.Momentary, 21),
                new CpFlightKeyInfo("K040", "A/P DISENGAGE (pulled)", CpFlightKeyKind.SwitchOn, 40, "A/P DISENGAGE"),
                new CpFlightKeyInfo("K041", "A/P DISENGAGE (normal)", CpFlightKeyKind.SwitchOff, groupLabel: "A/P DISENGAGE"),
            ],
            outputs: [],
            displays:
            [
                new CpFlightDisplayInfo("V03", "LCD HEADING", "HEADING"),
                new CpFlightDisplayInfo("V01", "LCD COURSE", "COURSE"),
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

            // Assert: buttons by button number, switches by button number, windows by command. A switch has the name of its group.
            var summary = steps.Select(step => $"{step.Kind} {step.Label}").ToArray();
            CollectionAssert.AreEqual(
                new[]
                {
                    "Button N1",
                    "Button ALT HLD",
                    "Switch FD F/O",
                    "Switch A/P DISENGAGE",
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
    }
}
