using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Tests;

namespace MobiFlightCpFlight.Protocol.Tests
{
    [TestClass]
    public class DisplayFormatterTests
    {
        #region Courses and heading

        [TestMethod]
        [DataRow(1, "123", "V01 123")]
        [DataRow(3, "90", "V03 090")]
        [DataRow(6, "0", "V06 000")]
        [DataRow(1, "360", "V01 000")]
        [DataRow(3, "-10", "V03 350")]
        [DataRow(6, "725", "V06 005")]
        public void TryFormat_ShouldWrapDegreesIntoRange_WhenDisplayIsCourseOrHeading(int index, string text, string expected)
        {
            // Arrange
            // Act
            var formatted = CpFlightMcp737DisplayFormatter.TryFormat(TestDevices.Mcp737el().FindDisplay($"V{index:D2}"), text, out string command);

            // Assert
            Assert.IsTrue(formatted);
            Assert.AreEqual(expected, command);
        }

        #endregion

        #region Speed

        [TestMethod]
        [DataRow("250", "V02 250")]
        [DataRow(" 250 ", "V02 250")]
        [DataRow("999", "V02 400")]
        [DataRow("50", "V02 100")]
        [DataRow("0", "V02 100")]
        public void TryFormat_ShouldClampKnots_WhenSpeedIsInKnots(string text, string expected)
        {
            // Arrange
            // Act
            var formatted = CpFlightMcp737DisplayFormatter.TryFormat(TestDevices.Mcp737el().FindDisplay("V02"), text, out string command);

            // Assert
            Assert.IsTrue(formatted);
            Assert.AreEqual(expected, command);
        }

        [TestMethod]
        [DataRow("0.78", "V02 .78")]
        [DataRow(".78", "V02 .78")]
        [DataRow("0,78", "V02 .78")]
        [DataRow("0.2", "V02 .40")]
        [DataRow("0.995", "V02 .99")]
        public void TryFormat_ShouldFormatMach_WhenSpeedIsBelowOne(string text, string expected)
        {
            // Arrange
            // Act
            var formatted = CpFlightMcp737DisplayFormatter.TryFormat(TestDevices.Mcp737el().FindDisplay("V02"), text, out string command);

            // Assert
            Assert.IsTrue(formatted);
            Assert.AreEqual(expected, command);
        }

        #endregion

        #region Altitude

        [TestMethod]
        [DataRow("12300", "V0412300")]
        [DataRow("12399", "V0412300")]
        [DataRow("50", "V0400000")]
        [DataRow("-5", "V0400000")]
        [DataRow("99999", "V0450000")]
        public void TryFormat_ShouldClampAndTruncateToHundreds_WhenDisplayIsAltitude(string text, string expected)
        {
            // Arrange
            // Act
            var formatted = CpFlightMcp737DisplayFormatter.TryFormat(TestDevices.Mcp737el().FindDisplay("V04"), text, out string command);

            // Assert
            Assert.IsTrue(formatted);
            Assert.AreEqual(expected, command);
        }

        #endregion

        #region Vertical speed

        [TestMethod]
        [DataRow("1500", "V05+1500")]
        [DataRow("+1500", "V05+1500")]
        [DataRow("-500", "V05-0500")]
        [DataRow("0", "V05+0000")]
        [DataRow("9000", "V05+6000")]
        [DataRow("-9000", "V05-6000")]
        public void TryFormat_ShouldAlwaysSendSignAndClamp_WhenDisplayIsVerticalSpeed(string text, string expected)
        {
            // Arrange
            // Act
            var formatted = CpFlightMcp737DisplayFormatter.TryFormat(TestDevices.Mcp737el().FindDisplay("V05"), text, out string command);

            // Assert
            Assert.IsTrue(formatted);
            Assert.AreEqual(expected, command);
        }

        #endregion

        #region Invalid input

        [TestMethod]
        [DataRow(1, "abc")]
        [DataRow(2, "")]
        [DataRow(4, null)]
        [DataRow(5, "   ")]
        [DataRow(7, "1")]
        [DataRow(0, "1")]
        public void TryFormat_ShouldReturnFalse_WhenTextIsNotANumberOrDisplayIsUnknown(int index, string text)
        {
            // Arrange
            // Act
            var formatted = CpFlightMcp737DisplayFormatter.TryFormat(TestDevices.Mcp737el().FindDisplay($"V{index:D2}"), text, out string command);

            // Assert
            Assert.IsFalse(formatted);
            Assert.IsNull(command);
        }

        #endregion
    }
}
