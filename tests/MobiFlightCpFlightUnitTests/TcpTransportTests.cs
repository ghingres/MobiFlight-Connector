using System.Net;
using System.Net.Sockets;
using System.Text;
using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Tests;
using MobiFlightCpFlight.Tests.Mocks;

namespace MobiFlightCpFlight.Session.Tests
{
    /// <summary>
    /// Tests of the TCP/IP transport against a fake panel: a listener on the loopback address. The tests never touch a
    /// real network, so the connect timeout itself cannot be exercised here; its text is tested separately.
    /// </summary>
    [TestClass]
    public class TcpTransportTests
    {
        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

        // How long a test waits for something that arrives over the loopback connection (normally under a millisecond).
        private const int WaitMilliseconds = 3000;

        /// <summary>A fake panel: listens on a free loopback port and hands out the connection a client made.</summary>
        private sealed class FakePanelServer : IDisposable
        {
            private readonly TcpListener testListener = new TcpListener(IPAddress.Loopback, 0);

            public FakePanelServer() => testListener.Start();

            public int Port => ((IPEndPoint)testListener.LocalEndpoint).Port;

            public TcpClient Accept()
            {
                var accepting = testListener.AcceptTcpClientAsync();
                Assert.IsTrue(accepting.Wait(WaitMilliseconds), "The client did not connect.");
                return accepting.Result;
            }

            public void Dispose() => testListener.Stop();
        }

        private static CpFlightTcpTransport CreateTransport(int port, List<string> diagnostics = null, string host = "127.0.0.1")
            => new CpFlightTcpTransport(host, port, ConnectTimeout, diagnostics is null ? null : diagnostics.Add);

        /// <summary>Reads from the transport until the text has arrived, because the bytes of one write can come in pieces.</summary>
        private static string ReadText(CpFlightTcpTransport transport, int expectedLength)
        {
            var received = new StringBuilder();
            var buffer = new byte[256];
            var deadline = DateTime.UtcNow.AddMilliseconds(WaitMilliseconds);
            while (received.Length < expectedLength && DateTime.UtcNow < deadline)
            {
                int count = transport.Read(buffer);
                if (count > 0) received.Append(Encoding.ASCII.GetString(buffer, 0, count));
                else Thread.Sleep(5);
            }

            return received.ToString();
        }

        #region Connecting

        [TestMethod]
        public async Task OpenAsync_ShouldConnectAndReportTheConnection_WhenThePanelListens()
        {
            // Arrange
            using var server = new FakePanelServer();
            List<string> diagnostics = [];
            using var transport = CreateTransport(server.Port, diagnostics);

            // Act
            await transport.OpenAsync();
            using var accepted = server.Accept();

            // Assert
            Assert.IsTrue(transport.IsOpen);
            Assert.HasCount(1, diagnostics);
            Assert.StartsWith("Connected to 127.0.0.1:" + server.Port, diagnostics[0]);
        }

        [TestMethod]
        public async Task Open_ShouldTakeOverTheConnection_WhenOpenAsyncAlreadyConnected()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            await transport.OpenAsync();
            using var accepted = server.Accept();

            // Act
            transport.Open();

            // Assert: no second connection was made, so the same server-side socket still works
            Assert.IsTrue(transport.IsOpen);
            transport.Write(Encoding.ASCII.GetBytes("Q001\0"));
            var received = new byte[5];
            Assert.AreEqual(5, accepted.GetStream().Read(received, 0, 5));
            Assert.AreEqual("Q001\0", Encoding.ASCII.GetString(received));
        }

        [TestMethod]
        public void Open_ShouldConnectAndWait_WhenOpenAsyncWasNotCalled()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);

            // Act
            transport.Open();
            using var accepted = server.Accept();

            // Assert
            Assert.IsTrue(transport.IsOpen);
        }

        [TestMethod]
        public async Task OpenAsync_ShouldFailAtTheConnectStageAndSayRefused_WhenNothingListens()
        {
            // Arrange: a port that was free a moment ago and has no listener now
            int freePort;
            using (var probe = new FakePanelServer()) freePort = probe.Port;
            using var transport = CreateTransport(freePort);

            // Act
            var error = await Assert.ThrowsExactlyAsync<CpFlightConnectException>(() => transport.OpenAsync());

            // Assert
            Assert.AreEqual(CpFlightConnectStage.Connect, error.Stage);
            Assert.Contains("refused the connection", error.Message);
            Assert.Contains("127.0.0.1:" + freePort, error.Message);
            Assert.IsFalse(transport.IsOpen);
        }

        [TestMethod]
        public async Task OpenAsync_ShouldFailAtTheResolveStage_WhenTheHostNameDoesNotExist()
        {
            // Arrange: ".invalid" is reserved and never resolves
            using var transport = CreateTransport(4500, host: "no-such-panel.invalid");

            // Act
            var error = await Assert.ThrowsExactlyAsync<CpFlightConnectException>(() => transport.OpenAsync());

            // Assert
            Assert.AreEqual(CpFlightConnectStage.Resolve, error.Stage);
            Assert.Contains("no-such-panel.invalid", error.Message);
        }

        [TestMethod]
        public void Constructor_ShouldRefuse_WhenTheHostPortOrTimeoutIsInvalid()
        {
            // Arrange
            // Act
            // Assert
            Assert.ThrowsExactly<ArgumentException>(() => new CpFlightTcpTransport(" ", 4500, ConnectTimeout));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new CpFlightTcpTransport("127.0.0.1", 0, ConnectTimeout));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new CpFlightTcpTransport("127.0.0.1", 65536, ConnectTimeout));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new CpFlightTcpTransport("127.0.0.1", 4500, TimeSpan.Zero));
        }

        #endregion

        #region Failure texts

        [TestMethod]
        public void DescribeConnectTimeout_ShouldNameTheAddressTheTimeAndTheDialog_WhenCalled()
        {
            // Arrange
            // Act
            var text = CpFlightTcpTransport.DescribeConnectTimeout("192.168.1.40", 4500, TimeSpan.FromSeconds(5));

            // Assert
            Assert.Contains("192.168.1.40:4500", text);
            Assert.Contains("within 5 s", text);
            Assert.Contains("CPFlight panels dialog", text);
        }

        [TestMethod]
        public void DescribeConnectError_ShouldGiveADifferentHintForEachKindOfFailure_WhenCalled()
        {
            // Arrange
            var refused = new SocketException((int)SocketError.ConnectionRefused);
            var unreachable = new SocketException((int)SocketError.NetworkUnreachable);
            var timedOut = new SocketException((int)SocketError.TimedOut);
            var other = new SocketException((int)SocketError.AccessDenied);

            // Act
            var refusedText = CpFlightTcpTransport.DescribeConnectError("panel", 4500, refused, ConnectTimeout);
            var unreachableText = CpFlightTcpTransport.DescribeConnectError("panel", 4500, unreachable, ConnectTimeout);
            var timedOutText = CpFlightTcpTransport.DescribeConnectError("panel", 4500, timedOut, ConnectTimeout);
            var otherText = CpFlightTcpTransport.DescribeConnectError("panel", 4500, other, ConnectTimeout);

            // Assert
            Assert.Contains("refused", refusedText);
            Assert.Contains("FS_COM", refusedText);
            Assert.Contains("no route", unreachableText);
            Assert.Contains("No answer from panel:4500", timedOutText);
            Assert.Contains("AccessDenied", otherText);
        }

        #endregion

        #region Reading and writing

        [TestMethod]
        public async Task Read_ShouldReturnZeroAtOnce_WhenNothingHasArrived()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            await transport.OpenAsync();
            using var accepted = server.Accept();

            // Act
            int count = transport.Read(new byte[64]);

            // Assert
            Assert.AreEqual(0, count);
            Assert.IsTrue(transport.IsOpen);
        }

        [TestMethod]
        public async Task Read_ShouldReturnTheBytesInOrder_WhenAFrameArrivesInTwoPieces()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            await transport.OpenAsync();
            using var accepted = server.Accept();
            var stream = accepted.GetStream();

            // Act
            stream.Write(Encoding.ASCII.GetBytes("KC"));
            stream.Flush();
            var first = ReadText(transport, 2);
            stream.Write(Encoding.ASCII.GetBytes("PF\0"));
            stream.Flush();
            var second = ReadText(transport, 3);

            // Assert
            Assert.AreEqual("KC", first);
            Assert.AreEqual("PF\0", second);
        }

        [TestMethod]
        public async Task Write_ShouldDeliverTheBytesToThePanel_WhenTheConnectionIsOpen()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            await transport.OpenAsync();
            using var accepted = server.Accept();

            // Act
            transport.Write(Encoding.ASCII.GetBytes("L0119\0"));

            // Assert
            var received = new byte[6];
            Assert.AreEqual(6, accepted.GetStream().Read(received, 0, 6));
            Assert.AreEqual("L0119\0", Encoding.ASCII.GetString(received));
        }

        [TestMethod]
        public void Write_ShouldRefuse_WhenTheConnectionWasNeverOpened()
        {
            // Arrange
            using var transport = CreateTransport(4500);

            // Act
            // Assert
            Assert.ThrowsExactly<InvalidOperationException>(() => transport.Write(new byte[] { 1 }));
        }

        [TestMethod]
        public async Task Read_ShouldMarkTheTransportClosed_WhenThePanelClosesTheConnection()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            await transport.OpenAsync();
            using var accepted = server.Accept();

            // Act
            accepted.Close();
            var deadline = DateTime.UtcNow.AddMilliseconds(WaitMilliseconds);
            while (transport.IsOpen && DateTime.UtcNow < deadline)
            {
                transport.Read(new byte[64]);
                Thread.Sleep(5);
            }

            // Assert
            Assert.IsFalse(transport.IsOpen);
        }

        [TestMethod]
        public async Task Read_ShouldStillReturnTheLastBytes_WhenThePanelSendsAndThenCloses()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            await transport.OpenAsync();
            var accepted = server.Accept();
            accepted.GetStream().Write(Encoding.ASCII.GetBytes("K999\0"));

            // Act
            accepted.Close();
            var text = ReadText(transport, 5);

            // Assert: the bytes sent before the close are not lost to the close detection
            Assert.AreEqual("K999\0", text);
        }

        [TestMethod]
        public async Task Close_ShouldEndTheConnectionAndAllowOpeningAgain_WhenCalled()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            await transport.OpenAsync();
            using var firstConnection = server.Accept();

            // Act
            transport.Close();
            var wasOpenAfterClose = transport.IsOpen;
            await transport.OpenAsync();
            using var secondConnection = server.Accept();

            // Assert
            Assert.IsFalse(wasOpenAfterClose);
            Assert.IsTrue(transport.IsOpen);
        }

        #endregion

        #region Together with the session

        // The session runs on a fake clock, so the timeouts of a real start-up do not have to be waited for.

        [TestMethod]
        public async Task Poll_ShouldFailWithATcpText_WhenThePanelAcceptsButNeverAnswers()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            var clock = new FakeClock();
            using var session = new CpFlightSession(transport, clock.Read, device: TestDevices.Mcp737el());
            await transport.OpenAsync();
            using var accepted = server.Accept();
            session.Start();

            // Act
            clock.AdvanceMs((int)CpFlightSession.IdentityTimeout.TotalMilliseconds + 100);
            session.Poll();

            // Assert
            Assert.AreEqual(CpFlightSessionState.Failed, session.State);
            Assert.Contains("did not answer Q001", session.FailureReason);
            Assert.Contains("127.0.0.1:" + server.Port, session.FailureReason);
            Assert.DoesNotContain("USB", session.FailureReason);
        }

        [TestMethod]
        public async Task Poll_ShouldFailWithATcpText_WhenThePanelClosesTheConnection()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            var clock = new FakeClock();
            using var session = new CpFlightSession(transport, clock.Read, device: TestDevices.Mcp737el());
            await transport.OpenAsync();
            var accepted = server.Accept();
            session.Start();

            // Act
            accepted.Close();
            var deadline = DateTime.UtcNow.AddMilliseconds(WaitMilliseconds);
            while (session.State == CpFlightSessionState.Starting && DateTime.UtcNow < deadline)
            {
                clock.AdvanceMs(10);
                session.Poll();
                Thread.Sleep(5);
            }

            // Assert
            Assert.AreEqual(CpFlightSessionState.Failed, session.State);
            Assert.Contains("TCP/IP connection", session.FailureReason);
            Assert.DoesNotContain("USB", session.FailureReason);
        }

        [TestMethod]
        public async Task Session_ShouldSendQ001AndReadTheIdentity_WhenThePanelAnswersOverTcp()
        {
            // Arrange
            using var server = new FakePanelServer();
            using var transport = CreateTransport(server.Port);
            var clock = new FakeClock();
            using var session = new CpFlightSession(transport, clock.Read, device: TestDevices.Mcp737el());
            await transport.OpenAsync();
            using var accepted = server.Accept();
            var stream = accepted.GetStream();

            // Act
            session.Start();
            var query = new byte[5];
            Assert.AreEqual(5, stream.Read(query, 0, 5));
            stream.Write(Encoding.ASCII.GetBytes("KCPF\0CPMCP737EL116\0"));
            var deadline = DateTime.UtcNow.AddMilliseconds(WaitMilliseconds);
            while (string.IsNullOrEmpty(session.Info.Model) && DateTime.UtcNow < deadline)
            {
                clock.AdvanceMs(10);
                session.Poll();
                Thread.Sleep(5);
            }

            // Assert
            Assert.AreEqual("Q001\0", Encoding.ASCII.GetString(query));
            Assert.AreEqual("MCP737EL", session.Info.Model);
            Assert.AreEqual(CpFlightSessionState.Starting, session.State);
        }

        #endregion
    }
}
