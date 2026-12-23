using Microsoft.VisualStudio.TestTools.UnitTesting;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Session;
using System;

namespace MobiFlightUnitTests.MobiFlight.Joysticks.CpFlight
{
    [TestClass]
    public class CpFlightAutoDetectorTests
    {
        /// <summary>A port that cannot be opened, with the exception the test chooses.</summary>
        private sealed class UnopenablePort(Exception error) : ICpFlightTransport
        {
            public bool IsOpen => false;

            public void Open() => throw error;

            public int Read(byte[] buffer) => 0;

            public void Write(byte[] data) { }

            public void Close() { }

            public void Dispose() { }
        }

        [TestMethod]
        public void TryDetect_ShouldReturnNullAndNotThrow_WhenCreatingTheTransportFails()
        {
            // Arrange: MobiFlight scans the ports for its own boards and must not be stopped by this.
            Func<string, ICpFlightTransport> factory = portName => throw new InvalidOperationException("no such port");

            // Act
            var endpoint = CpFlightAutoDetector.TryDetect("COM99", factory);

            // Assert
            Assert.IsNull(endpoint);
        }

        [TestMethod]
        public void TryDetect_ShouldReturnNullAndNotThrow_WhenThePortCannotBeOpened()
        {
            // Arrange
            Func<string, ICpFlightTransport> factory = portName => new UnopenablePort(new ArgumentException("The given port name is not valid."));

            // Act
            var endpoint = CpFlightAutoDetector.TryDetect("COM99", factory);

            // Assert
            Assert.IsNull(endpoint);
        }
    }
}
