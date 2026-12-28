using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Tests;

namespace MobiFlightCpFlight.Protocol.Tests
{
    /// <summary>Which outputs the guided output test may switch on.</summary>
    [TestClass]
    public class OutputTestPlanTests
    {
        /// <summary>A device with an output of every sort that matters to the test, listed in a fixed order.</summary>
        private static CpFlightDeviceDescription SmallDevice() => new(
            "TEST1",
            "Test panel",
            keys: [],
            outputs:
            [
                TestDevices.Led("N1", 21),
                TestDevices.Led("LAMP TEST", 90, verifyAfterSend: false),
                TestDevices.Led("SPEED", 22),
                TestDevices.Led("BATTERY", 95, verifyAfterSend: false),
                new CpFlightOutputInfo("NO OFF COMMAND", new Dictionary<int, string> { [1] = "L0097" }),
                new CpFlightOutputInfo("SPEED WINDOW", new Dictionary<int, string> { [0] = "X1002", [1] = "X1102" }, verifyAfterSend: false),
            ],
            displays: []);

        [TestMethod]
        public void Build_ShouldReturnNothing_WhenTheModelHasNoDeviceFile()
        {
            // Arrange
            // Act
            var outputs = CpFlightOutputTest.Build(null);

            // Assert
            Assert.IsEmpty(outputs);
        }

        [TestMethod]
        public void Build_ShouldListOnlyPlainLedsInFileOrder_WhenTheDeviceHasSpecialOutputs()
        {
            // Arrange
            var device = SmallDevice();

            // Act
            var outputs = CpFlightOutputTest.Build(device);

            // Assert: the outputs that are not repeated, and the one that cannot be switched off, are left out.
            CollectionAssert.AreEqual(new[] { "N1", "SPEED" }, outputs.ToArray());
        }

        [TestMethod]
        [DataRow("N1", true)]
        [DataRow("SPEED", true)]
        [DataRow("LAMP TEST", false)]
        [DataRow("BATTERY", false)]
        [DataRow("SPEED WINDOW", false)]
        [DataRow("NO OFF COMMAND", false)]
        [DataRow("NO SUCH OUTPUT", false)]
        [DataRow(null, false)]
        public void IsTestable_ShouldAllowOnlyPlainLeds_WhenAskedForAnId(string outputId, bool expected)
        {
            // Arrange
            var device = SmallDevice();

            // Act
            var testable = CpFlightOutputTest.IsTestable(device, outputId);

            // Assert
            Assert.AreEqual(expected, testable);
        }

        [TestMethod]
        public void IsTestable_ShouldBeFalse_WhenThereIsNoDevice()
        {
            // Arrange
            // Act
            var testable = CpFlightOutputTest.IsTestable(null, "N1");

            // Assert
            Assert.IsFalse(testable);
        }

        [TestMethod]
        public void Build_ShouldListTheSixteenLedsOfTheShippedEl_WhenTheDeviceFileIsLoaded()
        {
            // Arrange
            var device = TestDevices.Mcp737el();

            // Act
            var outputs = CpFlightOutputTest.Build(device);

            // Assert: 16 LEDs; the backlight, lamp test, battery, windows and special outputs are not offered.
            Assert.HasCount(16, outputs);
            CollectionAssert.Contains(outputs.ToList(), "N1");
            CollectionAssert.Contains(outputs.ToList(), "MA FD CAPT");
            CollectionAssert.DoesNotContain(outputs.ToList(), "LAMP TEST");
            CollectionAssert.DoesNotContain(outputs.ToList(), "BACKLIGHT");
            CollectionAssert.DoesNotContain(outputs.ToList(), "BATTERY");
        }
    }
}
