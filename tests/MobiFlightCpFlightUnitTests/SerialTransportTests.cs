using System.Diagnostics;
using MobiFlightCpFlight.Protocol;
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

        #region Writing and closing on the writer thread

        /// <summary>A port whose writes wait while <see cref="Gate"/> is closed, as a stalled USB driver does.</summary>
        private sealed class FakePort : ICpFlightSerialPort
        {
            public ManualResetEventSlim Gate { get; } = new(true);
            public ManualResetEventSlim WriteEntered { get; } = new(false);
            public ManualResetEventSlim Disposed { get; } = new(false);
            public System.Collections.Concurrent.ConcurrentQueue<byte> Written { get; } = new();
            public Exception WriteError { get; init; }
            public bool IsOpen { get; private set; }
            public int BytesToRead => 0;
            public void Open() => IsOpen = true;
            public int Read(byte[] buffer, int offset, int count) => 0;

            public void Write(byte[] data, int offset, int count)
            {
                WriteEntered.Set();
                Gate.Wait(TimeSpan.FromSeconds(20));
                if (WriteError is not null) throw WriteError;
                foreach (var value in data) Written.Enqueue(value);
            }

            public void Dispose()
            {
                IsOpen = false;
                Disposed.Set();
            }
        }

        private static CpFlightSerialTransport OpenTransport(FakePort port, int writeStallMs = 20000, int closeWaitMs = 10000)
        {
            var transport = new CpFlightSerialTransport("COM99", () => port, null,
                new CpFlightTimingInfo(writeStallMs: writeStallMs, closeWaitMs: closeWaitMs));
            transport.Open();
            return transport;
        }

        [TestMethod]
        public void Close_ShouldSendEverythingInOrderFirst_WhenCommandsAreQueued()
        {
            // Arrange
            var port = new FakePort();
            var transport = OpenTransport(port);

            // Act
            for (byte value = 0; value < 50; value++) transport.Write([value]);
            transport.Close();

            // Assert
            CollectionAssert.AreEqual(Enumerable.Range(0, 50).Select(value => (byte)value).ToArray(), port.Written.ToArray());
            Assert.IsTrue(port.Disposed.IsSet);
            Assert.IsFalse(transport.IsOpen);
        }

        [TestMethod]
        public void WriteAndClose_ShouldReturnSoon_WhenTheDriverHoldsAWrite()
        {
            // Arrange
            var port = new FakePort();
            port.Gate.Reset();
            var transport = OpenTransport(port, closeWaitMs: 100);
            var stopwatch = Stopwatch.StartNew();

            // Act
            transport.Write([1]);
            Assert.IsTrue(port.WriteEntered.Wait(TimeSpan.FromSeconds(10)));
            transport.Write([2]);
            transport.Close();
            var elapsed = stopwatch.Elapsed;

            // Assert: the fake driver would hold the write for 20 s.
            Assert.IsLessThan(TimeSpan.FromSeconds(10), elapsed);
            Assert.IsFalse(port.Disposed.IsSet);

            // The driver lets go: the port closes by itself and the command that still waited is dropped.
            port.Gate.Set();
            Assert.IsTrue(port.Disposed.Wait(TimeSpan.FromSeconds(10)));
            CollectionAssert.AreEqual(new byte[] { 1 }, port.Written.ToArray());
        }

        [TestMethod]
        public void Open_ShouldFailUntilTheDriverLetsGo_WhenAnEarlierWriteIsStillHeld()
        {
            // Arrange
            var stalledPort = new FakePort();
            stalledPort.Gate.Reset();
            var ports = new Queue<FakePort>([stalledPort, new FakePort()]);
            using var transport = new CpFlightSerialTransport("COM99", () => ports.Dequeue(), null, new CpFlightTimingInfo(closeWaitMs: 100));
            transport.Open();
            transport.Write([1]);
            Assert.IsTrue(stalledPort.WriteEntered.Wait(TimeSpan.FromSeconds(10)));
            transport.Close();

            // Act
            var exception = Assert.ThrowsExactly<IOException>(transport.Open);
            stalledPort.Gate.Set();
            var isOpenAgain = SpinWait.SpinUntil(() =>
            {
                try { transport.Open(); return true; }
                catch (IOException) { return false; }
            }, TimeSpan.FromSeconds(10));

            // Assert
            StringAssert.Contains(exception.Message, "COM99");
            Assert.IsTrue(isOpenAgain);
            Assert.IsTrue(transport.IsOpen);
        }

        [TestMethod]
        public void IsOpen_ShouldTurnFalseWithAReason_WhenAWriteStalls()
        {
            // Arrange
            var port = new FakePort();
            port.Gate.Reset();
            var transport = OpenTransport(port, writeStallMs: 50);

            // Act
            transport.Write([1]);
            var isClosed = SpinWait.SpinUntil(() => !transport.IsOpen, TimeSpan.FromSeconds(10));

            // Assert
            Assert.IsTrue(isClosed);
            StringAssert.Contains(transport.ClosedMessage, "50 ms");
            Assert.ThrowsExactly<IOException>(() => transport.Write([2]));
            port.Gate.Set();
            transport.Close();
        }

        [TestMethod]
        public void IsOpen_ShouldTurnFalseWithTheError_WhenAWriteFails()
        {
            // Arrange
            var transport = OpenTransport(new FakePort { WriteError = new IOException("device gone") });

            // Act
            transport.Write([1]);
            var isClosed = SpinWait.SpinUntil(() => !transport.IsOpen, TimeSpan.FromSeconds(10));

            // Assert
            Assert.IsTrue(isClosed);
            StringAssert.Contains(transport.ClosedMessage, "device gone");
            transport.Close();
        }

        #endregion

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
