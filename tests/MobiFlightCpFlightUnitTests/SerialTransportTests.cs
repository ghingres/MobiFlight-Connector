using MobiFlightCpFlight.Session;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class SerialTransportTests
    {
        [TestMethod]
        public void Close_ShouldNotThrow_WhenPortWasNeverOpened()
        {
            // Arrange
            var transport = new CpFlightSerialTransport("COM99");

            // Act
            transport.Close();

            // Assert
            Assert.IsFalse(transport.IsOpen);
        }

        [TestMethod]
        public void Dispose_ShouldNotThrow_WhenPortWasNeverOpened()
        {
            // Arrange
            var transport = new CpFlightSerialTransport("COM99", text => throw new InvalidOperationException("diagnostic subscriber bug"));

            // Act
            transport.Dispose();

            // Assert
            Assert.IsFalse(transport.IsOpen);
        }
    }
}
