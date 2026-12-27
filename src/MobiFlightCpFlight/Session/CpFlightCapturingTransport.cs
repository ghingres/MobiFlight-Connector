using System;
using System.Threading.Tasks;

namespace MobiFlightCpFlight.Session
{
    /// <summary>Something that records the traffic of a panel and can be asked for its <see cref="CpFlightCaptureWriter"/>.</summary>
    public interface ICpFlightCaptureSource
    {
        /// <summary>The capture file writer. Never null; it may have stopped (see <see cref="CpFlightCaptureWriter.IsActive"/>).</summary>
        CpFlightCaptureWriter Capture { get; }
    }

    /// <summary>
    /// A transport that passes everything to the real transport (serial port or TCP/IP connection) and writes a copy of
    /// every byte in both directions to a <see cref="CpFlightCaptureWriter"/>. The session on top of it behaves exactly
    /// as it would without the capture: it does not know the capture exists, and a failing capture (disk full) never
    /// disturbs the panel, because the writer swallows and reports its own failures.
    /// <para>
    /// Create it with <see cref="Wrap"/>, which also keeps the background-open behaviour of a TCP/IP transport.
    /// The wrapper owns the writer: disposing the wrapper closes the capture file.
    /// </para>
    /// </summary>
    public class CpFlightCapturingTransport : ICpFlightTransport, ICpFlightCaptureSource
    {
        private readonly ICpFlightTransport inner;

        /// <inheritdoc />
        public CpFlightCaptureWriter Capture { get; }

        /// <param name="inner">The real transport.</param>
        /// <param name="capture">The writer that receives the copy. Already opened by the caller.</param>
        public CpFlightCapturingTransport(ICpFlightTransport inner, CpFlightCaptureWriter capture)
        {
            ArgumentNullException.ThrowIfNull(inner);
            ArgumentNullException.ThrowIfNull(capture);

            this.inner = inner;
            Capture = capture;
        }

        /// <summary>
        /// Wraps a transport so its traffic is captured. A TCP/IP transport opens in the background
        /// (<see cref="ICpFlightAsyncOpen"/>); the result then does too, so the owner's start-up logic is unchanged.
        /// </summary>
        public static ICpFlightTransport Wrap(ICpFlightTransport inner, CpFlightCaptureWriter capture)
        {
            ArgumentNullException.ThrowIfNull(inner);
            ArgumentNullException.ThrowIfNull(capture);

            return inner is ICpFlightAsyncOpen
                ? new CpFlightCapturingAsyncTransport(inner, capture)
                : new CpFlightCapturingTransport(inner, capture);
        }

        public bool IsOpen => inner.IsOpen;

        public string ClosedMessage => inner.ClosedMessage;

        public string NoAnswerMessage => inner.NoAnswerMessage;

        public void Open()
        {
            try
            {
                inner.Open();
            }
            catch (Exception ex)
            {
                // The failure belongs to the caller, who handles and logs it; the capture only notes that it happened.
                Capture.Info($"Opening the connection failed ({ex.GetType().Name}).");
                throw;
            }

            Capture.Info("Connection opened.");
        }

        public int Read(byte[] buffer)
        {
            var count = inner.Read(buffer);
            if (count > 0) Capture.LogReceived(buffer, count);
            return count;
        }

        public void Write(byte[] data)
        {
            // Logged before the write, so a command that fails to go out is still in the file.
            Capture.LogSent(data);
            inner.Write(data);
        }

        public void Close()
        {
            inner.Close();
            Capture.Info("Connection closed.");
        }

        public void Dispose()
        {
            try
            {
                inner.Dispose();
            }
            finally
            {
                Capture.Dispose();
            }
        }
    }

    /// <summary>The capturing transport for a connection that is opened in the background (TCP/IP).</summary>
    public sealed class CpFlightCapturingAsyncTransport : CpFlightCapturingTransport, ICpFlightAsyncOpen
    {
        private readonly ICpFlightAsyncOpen asyncInner;

        public CpFlightCapturingAsyncTransport(ICpFlightTransport inner, CpFlightCaptureWriter capture)
            : base(inner, capture)
        {
            asyncInner = inner as ICpFlightAsyncOpen
                ?? throw new ArgumentException("The transport does not open in the background.", nameof(inner));
        }

        public async Task OpenAsync()
        {
            Capture.Info("Connecting.");

            try
            {
                await asyncInner.OpenAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // The caller handles and logs the failure (it names the stage); the capture only notes it.
                Capture.Info($"Connecting failed ({ex.GetType().Name}).");
                throw;
            }

            Capture.Info("Connected.");
        }
    }
}
