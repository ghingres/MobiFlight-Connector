using MobiFlightCpFlight.Session;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class SerialTransportTests
    {
        /// <summary>Counts the tries and fails the first <paramref name="failures"/> of them with a busy-port exception.</summary>
        private sealed class BusyPort
        {
            private readonly int failures;

            public BusyPort(int failures) => this.failures = failures;

            public int Tries { get; private set; }

            public void Open()
            {
                Tries++;
                if (Tries <= failures) throw new UnauthorizedAccessException("Access to the port 'COM5' is denied.");
            }
        }

        [TestMethod]
        public void OpenWithRetry_ShouldOpenAtOnceAndNotWait_WhenThePortIsFree()
        {
            // Arrange
            var port = new BusyPort(0);
            var waits = new List<TimeSpan>();

            // Act
            CpFlightSerialTransport.OpenWithRetry(port.Open, 3, TimeSpan.FromMilliseconds(200), waits.Add);

            // Assert
            Assert.AreEqual(1, port.Tries);
            Assert.IsEmpty(waits);
        }

        [TestMethod]
        public void OpenWithRetry_ShouldSucceedAndNoteTheRetries_WhenThePortIsBusyTwice()
        {
            // Arrange
            var port = new BusyPort(2);
            var waits = new List<TimeSpan>();
            var notes = new List<string>();

            // Act
            CpFlightSerialTransport.OpenWithRetry(port.Open, 3, TimeSpan.FromMilliseconds(200), waits.Add, notes.Add);

            // Assert: the third try opened it, after two waits of 200 ms.
            Assert.AreEqual(3, port.Tries);
            Assert.HasCount(2, waits);
            Assert.AreEqual(TimeSpan.FromMilliseconds(200), waits[0]);
            Assert.HasCount(2, notes);
            StringAssert.Contains(notes[0], "try 2 of 3");
            StringAssert.Contains(notes[1], "try 3 of 3");
        }

        [TestMethod]
        public void OpenWithRetry_ShouldPassOnTheBusyException_WhenThePortStaysBusy()
        {
            // Arrange
            var port = new BusyPort(int.MaxValue);
            var waits = new List<TimeSpan>();

            // Act and assert: another program really holds the port, so the caller still gets the failure.
            Assert.ThrowsExactly<UnauthorizedAccessException>(
                () => CpFlightSerialTransport.OpenWithRetry(port.Open, 3, TimeSpan.FromMilliseconds(200), waits.Add));
            Assert.AreEqual(3, port.Tries);
            Assert.HasCount(2, waits);
        }

        [TestMethod]
        public void OpenWithRetry_ShouldNotRetry_WhenTheFailureIsNotABusyPort()
        {
            // Arrange
            var tries = 0;
            var waits = new List<TimeSpan>();

            // Act and assert: a port that does not exist will not appear within 200 ms.
            Assert.ThrowsExactly<System.IO.IOException>(() => CpFlightSerialTransport.OpenWithRetry(
                () =>
                {
                    tries++;
                    throw new System.IO.IOException("The port 'COM99' does not exist.");
                },
                3, TimeSpan.FromMilliseconds(200), waits.Add));
            Assert.AreEqual(1, tries);
            Assert.IsEmpty(waits);
        }

        [TestMethod]
        public void OpenWithRetry_ShouldStillRetry_WhenTheNoteSubscriberThrows()
        {
            // Arrange
            var port = new BusyPort(1);

            // Act
            CpFlightSerialTransport.OpenWithRetry(
                port.Open, 3, TimeSpan.Zero, _ => { }, _ => throw new InvalidOperationException("subscriber bug"));

            // Assert
            Assert.AreEqual(2, port.Tries);
        }

        [TestMethod]
        public void OpenWithRetry_ShouldTryOnce_WhenTheAttemptCountIsBelowOne()
        {
            // Arrange
            var port = new BusyPort(int.MaxValue);

            // Act and assert
            Assert.ThrowsExactly<UnauthorizedAccessException>(
                () => CpFlightSerialTransport.OpenWithRetry(port.Open, 0, TimeSpan.Zero, _ => { }));
            Assert.AreEqual(1, port.Tries);
        }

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
