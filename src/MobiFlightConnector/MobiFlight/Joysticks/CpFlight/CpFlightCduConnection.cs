using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// The connection to an Ethernet CDU. There is no session as with the MCP737 panels: the CDU takes messages as soon as the
    /// TCP/IP connection is made. The connection is made in the background and made again when it is lost; a failure that
    /// repeats is logged once. It does not look into the messages.
    /// <para>
    /// Not thread safe. The controller calls every member with its own lock held, and the events arrive under that lock.
    /// </para>
    /// </summary>
    internal sealed class CpFlightCduConnection : ICpFlightLink
    {
        /// <summary>How long to wait before a failed connection is tried again.</summary>
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

        /// <summary>How long a reset waits before the connection is made again.</summary>
        private static readonly TimeSpan ResetPause = TimeSpan.FromMilliseconds(500);

        /// <summary>The most reads of one poll, so a CDU that never stops sending cannot hold up the other controllers.</summary>
        private const int MaxReadsPerPoll = 16;

        private readonly string name;
        private readonly CpFlightEndpoint endpoint;
        private readonly ICpFlightTransport transport;
        private readonly CpFlightBackgroundOpen backgroundOpen;
        private readonly Func<DateTime> now;
        private readonly byte[] buffer = new byte[1024];

        private DateTime nextAttempt = DateTime.MinValue;
        private string lastFailure = string.Empty;

        public event EventHandler Started;

        public event EventHandler Ready;

        /// <summary>Bytes arrived from the CDU. The array is used again for the next ones, so read it at once.</summary>
        public event Action<byte[], int> Received;

        public bool IsReady { get; private set; }

        /// <summary>The capture file writer of this CDU, or null when it is not being captured.</summary>
        public CpFlightCaptureWriter Capture => (transport as ICpFlightCaptureSource)?.Capture;

        /// <inheritdoc/>
        public void NoteInCapture(string text) => Capture?.Info(text);

        /// <param name="name">The controller name, used to prefix every log line.</param>
        /// <param name="endpoint">Where the CDU is.</param>
        /// <param name="transport">The TCP/IP connection.</param>
        /// <param name="now">The clock, replaced by a fake one in tests.</param>
        public CpFlightCduConnection(string name, CpFlightEndpoint endpoint, ICpFlightTransport transport, Func<DateTime> now)
        {
            ArgumentNullException.ThrowIfNull(endpoint);
            ArgumentNullException.ThrowIfNull(transport);
            ArgumentNullException.ThrowIfNull(now);

            this.name = name;
            this.endpoint = endpoint;
            this.transport = transport;
            this.now = now;
            backgroundOpen = transport is ICpFlightAsyncOpen asyncOpen ? new CpFlightBackgroundOpen(asyncOpen) : null;
        }

        /// <summary>Makes the connection when there is none and the retry delay of an earlier failure has passed. Called on every update.</summary>
        public void EnsureStarted()
        {
            if (IsReady || now() < nextAttempt) return;

            try
            {
                if (backgroundOpen is not null)
                {
                    if (!backgroundOpen.IsStarted)
                    {
                        Log.Instance.log($"{name}: connecting to {endpoint.ConnectionText} (timeout {endpoint.ConnectTimeoutSeconds} s).", LogSeverity.Debug);
                        backgroundOpen.Start();
                        return;
                    }

                    if (!backgroundOpen.TryFinish(out var failure)) return;
                    if (failure is not null)
                    {
                        Fail($"Cannot connect to {endpoint.ConnectionText} ({failure}).");
                        return;
                    }
                }

                transport.Open();
            }
            catch (Exception ex)
            {
                Fail($"Cannot connect to {endpoint.ConnectionText}: {ex.Message}");
                return;
            }

            IsReady = true;
            lastFailure = string.Empty;
            Log.Instance.log($"{name} is connected on {endpoint.ConnectionText}.", LogSeverity.Info);
            Capture?.Info("Connected.");
            Started?.Invoke(this, EventArgs.Empty);
            Ready?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Hands out what the CDU sent since the last call, and notices a lost connection.</summary>
        public void Poll()
        {
            if (!IsReady) return;

            try
            {
                for (var reads = 0; reads < MaxReadsPerPoll; reads++)
                {
                    var count = transport.Read(buffer);
                    if (count == 0) break;

                    Received?.Invoke(buffer, count);
                }
            }
            catch (Exception ex)
            {
                Fail($"{endpoint.ConnectionText}: reading failed ({ex.GetType().Name}: {ex.Message}).");
                return;
            }

            if (!transport.IsOpen) Fail(transport.ClosedMessage);
        }

        public bool Send(string command)
        {
            if (!IsReady) return false;

            try
            {
                transport.Write(CpFlightCduFrameBuilder.ToBytes(command));
                return true;
            }
            catch (Exception ex)
            {
                Fail($"{endpoint.ConnectionText}: sending failed ({ex.GetType().Name}: {ex.Message}).");
                return false;
            }
        }

        /// <summary>Closes the connection on the user's request; it is made again after a short pause.</summary>
        public void Reset()
        {
            Log.Instance.log($"{name}: the connection is reset on the user's request.", LogSeverity.Info);
            Capture?.Info("Reset requested by the user.");
            backgroundOpen?.Abandon();
            Close();
            lastFailure = string.Empty;
            nextAttempt = now() + ResetPause;
        }

        /// <summary>Closes the connection for good. A failure is logged and never thrown.</summary>
        public void Shutdown()
        {
            backgroundOpen?.Abandon();
            IsReady = false;

            try
            {
                transport.Dispose();
            }
            catch (Exception ex)
            {
                Log.Instance.log($"{name}: closing the connection to {endpoint.ConnectionText} failed ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Warn);
            }
        }

        // Closes the connection and tries again later. The same failure repeats while the CDU is switched off: it is logged once.
        private void Fail(string text)
        {
            // The reason is left out of the capture: it can name an address.
            Capture?.Info("The connection failed.");
            Close();
            nextAttempt = now() + RetryDelay;
            if (text == lastFailure) return;

            lastFailure = text;
            Log.Instance.log($"{name}: {text} Will retry.", LogSeverity.Warn);
        }

        private void Close()
        {
            IsReady = false;

            try
            {
                transport.Close();
            }
            catch (Exception ex)
            {
                Log.Instance.log($"{name}: closing the connection to {endpoint.ConnectionText} failed ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Debug);
            }
        }
    }
}
