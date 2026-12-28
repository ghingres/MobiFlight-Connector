using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Tests;

namespace MobiFlightCpFlight.Protocol.Tests
{
    /// <summary>The values the guided output test shows in the seven-segment windows.</summary>
    [TestClass]
    public class DisplayTestPlanTests
    {
        [TestMethod]
        public void Build_ShouldReturnNothing_WhenTheModelHasNoDeviceFile()
        {
            // Arrange
            // Act
            var steps = CpFlightDisplayTest.Build(null);

            // Assert
            Assert.IsEmpty(steps);
        }

        [TestMethod]
        public void Build_ShouldGiveEveryWindowOfTheShippedElTwoValues_WhenTheDeviceFileIsLoaded()
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            var steps = CpFlightDisplayTest.Build(device);

            // Assert: six windows, two values each, window by window in file order.
            Assert.HasCount(12, steps);
            CollectionAssert.AreEqual(
                device.Displays.SelectMany(display => new[] { display.DisplayId, display.DisplayId }).ToArray(),
                steps.Select(step => step.DisplayId).ToArray());
            Assert.AreEqual("188", steps[0].Value);
            Assert.AreEqual("359", steps[1].Value);
        }

        [TestMethod]
        public void Build_ShouldOfferOnlyValuesThePanelAccepts_WhenTheDeviceFileIsLoaded()
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            var steps = CpFlightDisplayTest.Build(device);

            // Assert: every value turns into a command, so none is clamped or refused by the formatter.
            foreach (var step in steps)
            {
                Assert.IsTrue(
                    CpFlightDisplayTest.TryGetCommand(device, step.DisplayId, step.Value, out _, out string command),
                    $"{step.DisplayId} {step.Value}");
                Assert.IsFalse(string.IsNullOrEmpty(command));
            }
        }

        [TestMethod]
        public void SwitchableOutputs_ShouldListEachOutputOnce_WhenTheDeviceFileIsLoaded()
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            var outputs = CpFlightDisplayTest.SwitchableOutputs(device);

            // Assert: in the order of the windows and their lists in the file; the V/S outputs are named twice, listed once.
            CollectionAssert.AreEqual(new[] { "SPEED WINDOW", "V/S WINDOW", "V/S" }, outputs.ToArray());
        }

        [TestMethod]
        public void SwitchableOutputs_ShouldReturnNothing_WhenTheModelHasNoDeviceFile()
        {
            // Arrange
            // Act
            var outputs = CpFlightDisplayTest.SwitchableOutputs(null);

            // Assert
            Assert.IsEmpty(outputs);
        }

        [TestMethod]
        [DataRow("V/S WINDOW", true)]
        [DataRow("SPEED WINDOW", true)]
        [DataRow("V/S", true)]
        [DataRow("N1", false)]
        [DataRow("LCD HEADING", false)]
        [DataRow("NO SUCH OUTPUT", false)]
        [DataRow(null, false)]
        public void IsSwitchable_ShouldOnlyAcceptOutputsAWindowNames_WhenTheDeviceFileIsLoaded(string outputId, bool expected)
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            bool result = CpFlightDisplayTest.IsSwitchable(device, outputId);

            // Assert
            Assert.AreEqual(expected, result);
        }

        [TestMethod]
        [DataRow("LCD HEADING", "")]
        [DataRow("LCD SPEED", "SPEED WINDOW")]
        [DataRow("LCD VERTICAL SPEED", "V/S WINDOW,V/S")]
        public void Build_ShouldNameTheOutputsSetFirst_WhenTheDeviceFileSaysSo(string displayId, string expectedPrerequisites)
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            var steps = CpFlightDisplayTest.Build(device).Where(step => step.DisplayId == displayId).ToList();

            // Assert
            Assert.HasCount(2, steps);
            foreach (var step in steps)
            {
                Assert.AreEqual(expectedPrerequisites, string.Join(",", step.Prerequisites));
            }
        }

        [TestMethod]
        public void Build_ShouldOfferNothingForAWindowWithoutTestValues_WhenTheFileLeavesThemOut()
        {
            // Arrange
            var device = new CpFlightDeviceDescription(
                "TEST1", "Test panel", [], [], [new CpFlightDisplayInfo("V03", "LCD THREE", "THREE")]);

            // Act
            var steps = CpFlightDisplayTest.Build(device);

            // Assert
            Assert.IsEmpty(steps);
        }

        [TestMethod]
        public void Build_ShouldTakeTheValuesInTheOrderOfTheFile_WhenAWindowHasSeveral()
        {
            // Arrange
            var device = new CpFlightDeviceDescription(
                "TEST1", "Test panel", [], [], [new CpFlightDisplayInfo("V03", "LCD THREE", "THREE", testValues: ["359", "188", "270"],
                    format: new CpFlightDisplayFormat(CpFlightDisplayFormatKind.Degrees))]);

            // Act
            var steps = CpFlightDisplayTest.Build(device);

            // Assert
            CollectionAssert.AreEqual(new[] { "359", "188", "270" }, steps.Select(step => step.Value).ToArray());
        }

        [TestMethod]
        public void TryGetCommand_ShouldRefuseAValueOfAnotherWindow_WhenTheFileLimitsTheValues()
        {
            // Arrange: 359 is a fine heading value, but this file only lists 188 for the window.
            var device = new CpFlightDeviceDescription(
                "TEST1", "Test panel", [], [], [new CpFlightDisplayInfo("V03", "LCD THREE", "THREE", testValues: ["188"],
                    format: new CpFlightDisplayFormat(CpFlightDisplayFormatKind.Degrees))]);

            // Act
            bool listed = CpFlightDisplayTest.TryGetCommand(device, "LCD THREE", "188", out _, out _);
            bool notListed = CpFlightDisplayTest.TryGetCommand(device, "LCD THREE", "359", out _, out _);

            // Assert
            Assert.IsTrue(listed);
            Assert.IsFalse(notListed);
        }

        [TestMethod]
        public void TryGetStartCommand_ShouldReturnTheVCommandOfTheStartValue_WhenTheFileGivesOne()
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            bool found = CpFlightDisplayTest.TryGetStartCommand(device, "LCD VERTICAL SPEED", out string window, out string command);

            // Assert
            Assert.IsTrue(found);
            Assert.AreEqual("V05", window);
            Assert.AreEqual("V05+1800", command);
        }

        [TestMethod]
        [DataRow("LCD HEADING")]
        [DataRow("LCD NOT THERE")]
        public void TryGetStartCommand_ShouldReturnFalse_WhenTheWindowHasNoStartValueOrIsUnknown(string displayId)
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            bool found = CpFlightDisplayTest.TryGetStartCommand(device, displayId, out _, out string command);

            // Assert
            Assert.IsFalse(found);
            Assert.IsNull(command);
        }

        [TestMethod]
        public void TryGetCommand_ShouldReturnTheWindowAndTheVCommand_WhenTheValueIsATestValue()
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            bool found = CpFlightDisplayTest.TryGetCommand(device, "LCD HEADING", "188", out string window, out string command);

            // Assert
            Assert.IsTrue(found);
            Assert.AreEqual("V03", window);
            Assert.AreEqual("V03 188", command);
        }

        [TestMethod]
        [DataRow("LCD HEADING", "200")]
        [DataRow("LCD HEADING", "")]
        [DataRow("LCD HEADING", null)]
        [DataRow("LCD NOT THERE", "188")]
        [DataRow(null, "188")]
        public void TryGetCommand_ShouldRefuse_WhenTheValueOrTheWindowIsNotOneOfTheTest(string displayId, string value)
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            bool found = CpFlightDisplayTest.TryGetCommand(device, displayId, value, out _, out string command);

            // Assert
            Assert.IsFalse(found);
            Assert.IsNull(command);
        }

        [TestMethod]
        public void TryGetCommand_ShouldRefuse_WhenThereIsNoDevice()
        {
            // Arrange
            // Act
            bool found = CpFlightDisplayTest.TryGetCommand(null, "LCD HEADING", "188", out _, out _);

            // Assert
            Assert.IsFalse(found);
        }
    }
}
