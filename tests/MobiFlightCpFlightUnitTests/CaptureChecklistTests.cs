using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Tests;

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
            ],
            encoders: [new CpFlightEncoderInfo("V01", "COURSE", 48), new CpFlightEncoderInfo("V03", "HEADING", 50)]);

        private static string[] Summary(IEnumerable<CpFlightChecklistStep> steps)
            => steps.Select(step => $"{step.Kind} {step.Label}{(step.Positions.Count > 0 ? ": " + string.Join(",", step.Positions) : "")}"
                + $"{(step.Value.Length > 0 ? " = " + step.Value : "")}{(step.Count > 0 ? " x" + step.Count : "")}").ToArray();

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

        [TestMethod]
        public void Build_ShouldGiveEveryKindOfModuleControlAStep_WhenTheDeviceIsAModule()
        {
            // Arrange
            var device = new CpFlightDeviceDescription("MODULE", "Module",
                keys:
                [
                    new CpFlightKeyInfo("Z1", "TEST", CpFlightKeyKind.Momentary, 1, releaseCommand: "Z2"),
                    new CpFlightKeyInfo("M2", "MAP", CpFlightKeyKind.Position, 4, "MODE"),
                    new CpFlightKeyInfo("M1", "APP", CpFlightKeyKind.Position, 3, "MODE"),
                ],
                outputs: [], displays: [],
                encoders:
                [
                    new CpFlightEncoderInfo("V09", "BANK ANGLE", 48),
                    new CpFlightEncoderInfo("V10", "MINS", 49, kind: CpFlightEncoderKind.Relative, decreaseButton: 5, increaseButton: 6),
                    new CpFlightEncoderInfo("AN1", "TILT", 50, kind: CpFlightEncoderKind.Position),
                    new CpFlightEncoderInfo("AN2", "VOL", 51, kind: CpFlightEncoderKind.Position, offAbove: 700, onButton: 7),
                ],
                values:
                [
                    new CpFlightValueInfo("F", "FREQUENCY", CpFlightValueKind.NavFrequency, 52, ["E003502"], testValues: ["110.30", "113.65"]),
                    new CpFlightValueInfo("S", "STANDBY", CpFlightValueKind.PlainNumber, 53, ["HF1S"]),
                ]);

            // Act
            var steps = CpFlightCaptureChecklist.Build(device, new CpFlightChecklistOptions(knobClicks: 4, holdSeconds: 5));

            // Assert
            CollectionAssert.AreEqual(
                new[]
                {
                    "HoldButton TEST x5", "Selector MODE: APP,MAP", "NumberKnob BANK ANGLE", "StepKnob MINS x4", "StepKnobFast MINS",
                    "RangeKnob TILT", "RangeKnobWithOff VOL", "Value FREQUENCY = 110.30", "Value FREQUENCY = 113.65", "Value STANDBY",
                },
                Summary(steps));
        }

        [TestMethod]
        public void Build_ShouldLeaveOutAWindowWithoutAKnob_WhenItOnlyShowsSomething()
        {
            // Arrange
            var device = new CpFlightDeviceDescription("TRIM", "Trim", keys: [], outputs: [], displays: [new CpFlightDisplayInfo("E02EC04", "LCD TRIM", "TRIM")]);

            // Act
            var steps = CpFlightCaptureChecklist.Build(device);

            // Assert
            Assert.IsEmpty(steps);
        }

        [TestMethod]
        public void Build_ShouldCoverEveryControlOfEveryModule_WhenTheShippedFilesAreUsed()
        {
            // Arrange
            var problems = new List<string>();
            var modules = CpFlightModuleDeviceCatalog.LoadFolder(TestDevices.DeviceFolder, problems);

            // Act
            var uncovered = modules.SelectMany(module =>
            {
                var labels = CpFlightCaptureChecklist.Build(module.Device).Select(step => step.Label).ToHashSet();
                return module.Device.Keys.Select(key => key.GroupLabel ?? key.Label)
                    .Concat(module.Device.Encoders.Select(encoder => encoder.Label))
                    .Concat(module.Device.Values.Select(value => value.Label))
                    .Where(label => !labels.Contains(label)).Select(label => $"{module.Id}: {label}");
            }).ToList();

            // Assert
            Assert.IsEmpty(problems);
            Assert.IsNotEmpty(modules);
            Assert.IsEmpty(uncovered, string.Join("; ", uncovered));
        }
    }
}
