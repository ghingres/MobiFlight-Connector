using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace MobiFlightCpFlight.Session
{
    /// <summary>
    /// A TCP/IP connection to a CPFlight panel that has an Ethernet socket (the MCP737PRO2 and PRO3). EXPERIMENTAL: the
    /// wire protocol over TCP is not documented by CPFlight. This class assumes that the panel sends and expects the
    /// same ASCII frames as on the serial port, and that MobiFlight is the client that connects to the panel.
    /// If either assumption is wrong, the log shows it at the connect or the "no answer to Q001" stage.
    ///
    /// The session never waits on the network: the owner calls <see cref="OpenAsync"/> in the background first, and the
    /// later <see cref="Open"/> only takes over the finished connection. <see cref="Read"/> never blocks.
    /// </summary>
    public sealed class TcpCpFlightTransport : ICpFlightTransport, ICpFlightAsyncOpen
    {
        /// <summary>A silent link (power off, cable pulled) is noticed by the operating system after about this long.</summary>
        public static readonly TimeSpan KeepAliveTime = TimeSpan.FromSeconds(10);

        /// <summary>Time between keep-alive probes once the link has been silent for <see cref="KeepAliveTime"/>.</summary>
        public static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(3);

        /// <summary>Unanswered keep-alive probes after which the connection counts as lost.</summary>
        public const int KeepAliveRetryCount = 3;

        /// <summary>A send that does not finish within this time counts as a lost connection.</summary>
        private const int SendTimeoutMilliseconds = 500;

        private readonly string _host;
        private readonly int _port;
        private readonly TimeSpan _connectTimeout;
        private readonly Action<string> _diagnostic;
        private readonly Lock _gate = new Lock();

        private Socket _socket;

        // True while the connection is believed to be up. Read by the polling thread, written by the connect task.
        private volatile bool _isOpen;

        // True after OpenAsync finished and before Open took the connection over.
        private bool _isConnectedInBackground;
        private bool _isDisposed;

        /// <param name="host">Host name or IPv4 address of the panel.</param>
        /// <param name="port">TCP port of the panel.</param>
        /// <param name="connectTimeout">How long name lookup and connect may take together.</param>
        /// <param name="diagnostic">Receives one line for each stage that worked (name resolved, connected). Optional.</param>
        public TcpCpFlightTransport(string host, int port, TimeSpan connectTimeout, Action<string> diagnostic = null)
        {
            if (string.IsNullOrWhiteSpace(host)) throw new ArgumentException("The host must not be empty.", nameof(host));
            if (port < 1 || port > CpFlightEndpointList.MaxTcpPort) throw new ArgumentOutOfRangeException(nameof(port));
            if (connectTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(connectTimeout));

            _host = host.Trim();
            _port = port;
            _connectTimeout = connectTimeout;
            _diagnostic = diagnostic;
        }

        /// <summary>True while the connection is up; turns false by itself when the panel or the network closes it.</summary>
        public bool IsOpen => _isOpen && _socket != null;

        public string ClosedMessage =>
            $"The TCP/IP connection to {_host}:{_port} closed (panel switched off, cable pulled or network lost).";

        public string NoAnswerMessage =>
            $"Connected to {_host}:{_port}, but the panel did not answer Q001. The port may be wrong, the device may not be " +
            "a CPFlight panel, or another program (for example CPFlight's FS_COM) may already hold the connection.";

        /// <summary>
        /// Connects and waits for the result. Use <see cref="OpenAsync"/> from the polling thread instead; this blocks for
        /// up to the connect timeout. If <see cref="OpenAsync"/> has already connected, this only takes that connection over.
        /// </summary>
        public void Open()
        {
            lock (_gate)
            {
                if (_isConnectedInBackground && _isOpen)
                {
                    _isConnectedInBackground = false;
                    return;
                }
            }

            OpenAsync().GetAwaiter().GetResult();

            lock (_gate)
            {
                _isConnectedInBackground = false;
            }
        }

        /// <summary>Looks up the host and connects within the connect timeout. Faults with a <see cref="CpFlightConnectException"/>.</summary>
        public async Task OpenAsync()
        {
            CloseSocket();

            var stopwatch = Stopwatch.StartNew();
            using var timeout = new CancellationTokenSource(_connectTimeout);

            var addresses = await ResolveAsync(timeout.Token).ConfigureAwait(false);
            var (socket, address) = await ConnectAsync(addresses, timeout.Token).ConfigureAwait(false);

            socket.NoDelay = true;
            socket.SendTimeout = SendTimeoutMilliseconds;
            ConfigureKeepAlive(socket);

            lock (_gate)
            {
                if (_isDisposed)
                {
                    socket.Dispose();
                    throw new ObjectDisposedException(nameof(TcpCpFlightTransport));
                }

                _socket = socket;
                _isOpen = true;
                _isConnectedInBackground = true;
            }

            _diagnostic?.Invoke($"Connected to {address}:{_port} in {stopwatch.ElapsedMilliseconds} ms.");
        }

        /// <summary>Copies the bytes that have arrived, never waits, and notices when the other side closed the connection.</summary>
        public int Read(byte[] buffer)
        {
            var socket = _socket;
            if (socket == null || !_isOpen) return 0;

            try
            {
                int available = socket.Available;
                if (available > 0)
                    return socket.Receive(buffer, 0, Math.Min(available, buffer.Length), SocketFlags.None);

                // Readable with nothing to read means the peer closed the connection (or reset it).
                // The second Available check covers bytes that arrived between the two calls.
                if (socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0)
                    MarkClosed();
            }
            catch (SocketException)
            {
                MarkClosed();
            }
            catch (ObjectDisposedException)
            {
                MarkClosed();
            }

            return 0;
        }

        public void Write(byte[] data)
        {
            var socket = _socket;
            if (socket == null || !_isOpen) throw new InvalidOperationException("The TCP/IP connection is not open.");

            try
            {
                int sent = 0;
                while (sent < data.Length)
                    sent += socket.Send(data, sent, data.Length - sent, SocketFlags.None);
            }
            catch (SocketException ex)
            {
                MarkClosed();
                throw new IOException($"Sending to {_host}:{_port} failed: {ex.Message}", ex);
            }
        }

        public void Close() => CloseSocket();

        public void Dispose()
        {
            lock (_gate)
            {
                _isDisposed = true;
            }

            CloseSocket();
        }

        #region Connecting

        private async Task<IPAddress[]> ResolveAsync(CancellationToken timeout)
        {
            if (IPAddress.TryParse(_host, out var literal)) return [literal];

            IPAddress[] found;
            try
            {
                found = await Dns.GetHostAddressesAsync(_host, timeout).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex)
            {
                throw new CpFlightConnectException(CpFlightConnectStage.Resolve, DescribeResolveTimeout(_host, _connectTimeout), ex);
            }
            catch (SocketException ex)
            {
                throw new CpFlightConnectException(CpFlightConnectStage.Resolve, DescribeResolveFailure(_host), ex);
            }

            // The panels are IPv4 devices: try those first, in case the name also has an IPv6 address.
            var ordered = found
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork || a.AddressFamily == AddressFamily.InterNetworkV6)
                .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                .ToArray();
            if (ordered.Length == 0)
                throw new CpFlightConnectException(CpFlightConnectStage.Resolve, DescribeResolveFailure(_host));

            _diagnostic?.Invoke($"Resolved {_host} to {ordered[0]}.");
            return ordered;
        }

        private async Task<(Socket Socket, IPAddress Address)> ConnectAsync(IPAddress[] addresses, CancellationToken timeout)
        {
            SocketException lastError = null;

            foreach (var address in addresses)
            {
                var candidate = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await candidate.ConnectAsync(new IPEndPoint(address, _port), timeout).ConfigureAwait(false);
                    return (candidate, address);
                }
                catch (OperationCanceledException ex)
                {
                    candidate.Dispose();
                    throw new CpFlightConnectException(CpFlightConnectStage.Connect, DescribeConnectTimeout(_host, _port, _connectTimeout), ex);
                }
                catch (SocketException ex)
                {
                    candidate.Dispose();
                    lastError = ex;
                }
            }

            throw new CpFlightConnectException(CpFlightConnectStage.Connect, DescribeConnectError(_host, _port, lastError, _connectTimeout), lastError);
        }

        // Without keep-alive a panel that is switched off or unplugged leaves the connection looking open for a long time.
        private void ConfigureKeepAlive(Socket socket)
        {
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, (int)KeepAliveTime.TotalSeconds);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, (int)KeepAliveInterval.TotalSeconds);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, KeepAliveRetryCount);
            }
            catch (Exception ex) when (ex is SocketException || ex is PlatformNotSupportedException)
            {
                // Not fatal: a dropped link is then noticed later, when a send fails.
                _diagnostic?.Invoke($"Could not set the TCP keep-alive options ({ex.Message}); a lost connection may be noticed late.");
            }
        }

        #endregion

        #region Failure texts

        // The texts are complete sentences for the log, and are kept separate so they can be tested without a network.

        internal static string DescribeResolveFailure(string host)
            => $"Cannot find the host '{host}'. Check the spelling, or use the panel's IP address.";

        internal static string DescribeResolveTimeout(string host, TimeSpan timeout)
            => $"Looking up the host '{host}' took longer than {timeout.TotalSeconds:0.#} s. Use the panel's IP address instead of a name.";

        internal static string DescribeConnectTimeout(string host, int port, TimeSpan timeout)
            => $"No answer from {host}:{port} within {timeout.TotalSeconds:0.#} s. Check the IP address, that the panel is switched on " +
               "and on the same network, and that no firewall blocks the port. The time can be changed in the CPFlight panels dialog.";

        internal static string DescribeConnectError(string host, int port, SocketException error, TimeSpan timeout)
        {
            switch (error?.SocketErrorCode)
            {
                case SocketError.ConnectionRefused:
                    return $"{host}:{port} refused the connection. Nothing is listening on that port: check the port number, " +
                           "and close other programs (for example CPFlight's FS_COM) that may already be connected to the panel.";

                case SocketError.HostUnreachable:
                case SocketError.NetworkUnreachable:
                    return $"There is no route to {host}:{port}. Check that this PC and the panel are on the same network " +
                           "and that the IP address is right.";

                case SocketError.TimedOut:
                    return DescribeConnectTimeout(host, port, timeout);

                default:
                    return $"Cannot connect to {host}:{port}: {error?.Message} ({error?.SocketErrorCode}).";
            }
        }

        #endregion

        private void MarkClosed() => _isOpen = false;

        private void CloseSocket()
        {
            Socket socket;
            lock (_gate)
            {
                socket = _socket;
                _socket = null;
                _isOpen = false;
                _isConnectedInBackground = false;
            }

            if (socket == null) return;

            try
            {
                socket.Shutdown(SocketShutdown.Both);
            }
            catch (SocketException)
            {
                // The other side closed first; there is nothing left to shut down.
            }
            catch (ObjectDisposedException)
            {
                // Already closed.
            }

            socket.Dispose();
        }
    }
}
