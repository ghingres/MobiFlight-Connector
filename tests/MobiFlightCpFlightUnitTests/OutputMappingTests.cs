using MobiFlightCpFlight.Tests;
using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Protocol.Tests
{
    [TestClass]
    public class OutputMappingTests
    {
        [TestMethod]
        [DataRow("N1", 1, "L0121")]
        [DataRow("N1", 0, "L1121")]
        [DataRow("V/S", 1, "L0131")]
        [DataRow("MA FD CAPT", 1, "L0137")]
        [DataRow("MA FD F/O", 0, "L1117")]
        [DataRow("BACKLIGHT", 1, "L0198")]
        [DataRow("LAMP TEST", 0, "L1188")]
        [DataRow("IAS/MACH MODE", 0, "L1155")]
        [DataRow("IAS/MACH MODE", 1, "L1055")]
        [DataRow("SPEED LETTER", 0, "L1196")]
        [DataRow("SPEED LETTER", 1, "L0196")]
        [DataRow("SPEED LETTER", 2, "L2196")]
        [DataRow("A/T DISENGAGE", 1, "L0097")]
        [DataRow("BATTERY", 0, "L1195")]
        [DataRow("BATTERY", 1, "L0195")]
        [DataRow("SPEED WINDOW", 0, "X1002")]
        [DataRow("SPEED WINDOW", 1, "X1102")]
        [DataRow("V/S WINDOW", 0, "X1005")]
        [DataRow("V/S WINDOW", 1, "X1105")]
        public void ToCommand_ShouldBuildPanelCommand_WhenStateChanges(string id, int state, string expected)
        {
            // Arrange
            var output = TestDevices.Mcp737el().FindOutput(id);

            // Act
            var command = output.ToCommand(state);

            // Assert
            Assert.AreEqual(expected, command);
        }

        [TestMethod]
        public void ToCommand_ShouldReturnNull_WhenAutoThrottleDisengageIsReleased()
        {
            // Arrange
            var output = TestDevices.Mcp737el().FindOutput("A/T DISENGAGE");

            // Act
            var command = output.ToCommand(0);

            // Assert
            Assert.IsNull(command);
        }

        [TestMethod]
        [DataRow("N1", 7, 1)]
        [DataRow("N1", -1, 0)]
        [DataRow("A/T DISENGAGE", 0, 0)]
        [DataRow("A/T DISENGAGE", 3, 1)]
        [DataRow("N1", 0, 0)]
        [DataRow("SPEED LETTER", 0, 0)]
        [DataRow("SPEED LETTER", 1, 1)]
        [DataRow("SPEED LETTER", 5, 2)]
        public void NormalizeState_ShouldFoldToDistinctValues_WhenStateIsOutOfRange(string id, int state, int expected)
        {
            // Arrange
            var output = TestDevices.Mcp737el().FindOutput(id);

            // Act
            var normalized = output.NormalizeState(state);

            // Assert
            Assert.AreEqual(expected, normalized);
        }

        [TestMethod]
        public void All_ShouldHaveUniqueIdsAndCommands_WhenListed()
        {
            // Arrange
            // Act
            var ids = TestDevices.Mcp737el().Outputs.Select(o => o.Id).ToList();
            var commands = TestDevices.Mcp737el().Outputs.SelectMany(o => o.States.Values).ToList();

            // Assert
            Assert.HasCount(ids.Distinct().Count(), ids);
            Assert.HasCount(commands.Distinct().Count(), commands);
        }

        [TestMethod]
        public void ToCommand_ShouldSendNothing_WhenAStateInTheMiddleIsNotListed()
        {
            // Arrange
            var output = new CpFlightOutputInfo("LIGHT", new Dictionary<int, string> { [0] = "OFF", [2] = "BLINK" });

            // Act
            var command = output.ToCommand(1);

            // Assert
            Assert.IsNull(command);
        }

        [TestMethod]
        public void Constructor_ShouldThrow_WhenThereIsNoState()
        {
            // Arrange
            // Act
            // Assert
            Assert.ThrowsExactly<ArgumentException>(() => new CpFlightOutputInfo("LIGHT", new Dictionary<int, string>()));
        }

        [TestMethod]
        public void Find_ShouldReturnNull_WhenIdIsUnknown()
        {
            // Arrange
            // Act
            var output = TestDevices.Mcp737el().FindOutput("NOPE");

            // Assert
            Assert.IsNull(output);
        }
    }
}
