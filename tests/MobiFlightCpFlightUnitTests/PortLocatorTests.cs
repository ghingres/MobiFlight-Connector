using MobiFlightCpFlight.Session;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class PortLocatorTests
    {
        [TestMethod]
        public void TryParsePnpEntity_ShouldReturnPortAndIds_WhenEntryIsAnFtdiSerialPort()
        {
            // Arrange
            // Act
            var parsed = CpFlightPortLocator.TryParsePnpEntity(
                "FTDIBUS\\COMPORT&VID_0403&PID_6001",
                "CPflight serial adapter (COM5)",
                "FTDIBUS\\VID_0403+PID_6001+ABC123A\\0000",
                out var info);

            // Assert
            Assert.IsTrue(parsed);
            Assert.AreEqual("COM5", info.PortName);
            Assert.AreEqual(0x0403, info.VendorId);
            Assert.AreEqual(0x6001, info.ProductId);
            Assert.AreEqual("ABC123A", info.ChipSerial);
        }

        [TestMethod]
        [DataRow(null, "USB Serial Port (COM3)")]
        [DataRow("USB\\VID_0403&PID_6001", "USB Serial Port")]
        [DataRow("ACPI\\PNP0501", "Communications Port (COM1)")]
        public void TryParsePnpEntity_ShouldReturnFalse_WhenEntryHasNoIdsOrNoPortName(string hardwareId, string caption)
        {
            // Arrange
            // Act
            var parsed = CpFlightPortLocator.TryParsePnpEntity(hardwareId, caption, null, out _);

            // Assert
            Assert.IsFalse(parsed);
        }
    }
}
