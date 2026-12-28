using System;
using System.IO;
using System.Threading;
using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Session
{
    /// <summary>
    /// The serial port of a panel. Writing and closing happen on a thread of their own (<see cref="CpFlightSerialWriter"/>),
    /// so a driver that holds a write never blocks the caller, which may be the window's thread.
    /// </summary>
    public sealed class CpFlightSerialTransport : ICpFlightTransport
    {
        private readonly string portName;
        private readonly Action<string> diagnostic;
        private readonly TimeSpan writeStall;
        private readonly TimeSpan closeWait;
        private readonly Func<ICpFlightSerialPort> createPort;
        private ICpFlightSerialPort port;
        private CpFlightSerialWriter writer;

        // The writer of an earlier connection whose port could not be closed yet, because the driver still holds a write.
        private CpFlightSerialWriter blockedWriter;

        /// <param name="portName">Windows name of the serial port, for example COM3.</param>
        /// <param name="diagnostic">
        /// Receives a note when closing the port failed, which is normal after the cable was pulled. Optional; it may be
        /// called from the writer thread.
        /// </param>
        /// <param name="baudRate">The baud rate of the model, from the family catalogue. Defaults to the MCP737 rate.</param>
        /// <param name="timing">The timings of the model, from its device file. Null uses the defaults.</param>
        public CpFlightSerialTransport(string portName, Action<string> diagnostic = null, int baudRate = CpFlightFamilyModel.DefaultBaudRate,
            CpFlightTimingInfo timing = null)
            : this(portName, () => new CpFlightWindowsSerialPort(portName, baudRate), diagnostic, timing)
        {
        }

        /// <summary>For tests: a transport on a port that the test supplies.</summary>
        internal CpFlightSerialTransport(string portName, Func<ICpFlightSerialPort> createPort, Action<string> diagnostic, CpFlightTimingInfo timing)
        {
            timing ??= new CpFlightTimingInfo();
            this.portName = portName;
            this.createPort = createPort;
            this.diagnostic = diagnostic;
            this.writeStall = timing.WriteStall;
            this.closeWait = timing.CloseWait;
        }

        /// <summary>How often <see cref="Open"/> tries a port that Windows reports as busy, the first try included.</summary>
        public const int OpenAttempts = 3;

        /// <summary>How long <see cref="Open"/> waits before it tries a busy port again.</summary>
        public static readonly TimeSpan OpenRetryDelay = TimeSpan.FromMilliseconds(200);

        /// <summary>True while the port is open and takes commands; turns false when a write failed or stalled.</summary>
        public bool IsOpen => port is not null && port.IsOpen && writer.Failure is null;

        public string ClosedMessage => writer?.Failure is string reason
            ? $"Sending to {this.portName} failed: {reason}. If this repeats, unplug the USB cable of the panel and plug it in again."
            : "The serial port closed (USB cable unplugged?).";

        /// <summary>
        /// Opens the port. A port that Windows reports as busy is tried again a few times, because the previous owner
        /// (often this program, a moment ago, when the controllers were restarted) may still be releasing it: closing a
        /// serial port returns before Windows has let go of it. A port that stays busy (another program really holds it)
        /// fails with the same exception as before, after <see cref="OpenAttempts"/> tries.
        /// </summary>
        public void Open() => OpenWithRetry(OpenOnce, OpenAttempts, OpenRetryDelay, Thread.Sleep, diagnostic);

        /// <summary>
        /// Calls <paramref name="openOnce"/> and, while it throws <see cref="UnauthorizedAccessException"/> (the
        /// exception a busy port gives), calls it again after <paramref name="delay"/>, up to <paramref name="attempts"/>
        /// times in all. The last exception is passed on unchanged. Any other exception is passed on at once.
        /// </summary>
        /// <param name="openOnce">One try to open the port.</param>
        /// <param name="attempts">How many tries in all, the first included. Values below 1 count as 1.</param>
        /// <param name="delay">The wait between two tries.</param>
        /// <param name="sleep">Does the waiting. Tests pass a fake, so they need no real delay.</param>
        /// <param name="report">Receives a note before each new try. Optional; a subscriber that throws is ignored.</param>
        public static void OpenWithRetry(Action openOnce, int attempts, TimeSpan delay, Action<TimeSpan> sleep, Action<string> report = null)
        {
            ArgumentNullException.ThrowIfNull(openOnce);
            ArgumentNullException.ThrowIfNull(sleep);

            var tries = Math.Max(1, attempts);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    openOnce();
                    return;
                }
                catch (UnauthorizedAccessException) when (attempt < tries)
                {
                    try
                    {
                        report?.Invoke($"The port is busy; trying again in {delay.TotalMilliseconds:0} ms (try {attempt + 1} of {tries}).");
                    }
                    catch (Exception)
                    {
                        // A broken note must not stop the retry.
                    }

                    sleep(delay);
                }
            }
        }

        private void OpenOnce()
        {
            if (blockedWriter is not null && !blockedWriter.IsFinished)
                throw new IOException($"{this.portName} is still held by a command it did not accept. Unplug the USB cable of the panel and plug it in again.");
            blockedWriter = null;

            // A port left over from an unplugged device cannot be reopened.
            Close();

            var newPort = createPort();
            try
            {
                newPort.Open();
            }
            catch (Exception)
            {
                newPort.Dispose();
                throw;
            }

            port = newPort;
            writer = new CpFlightSerialWriter(newPort, this.writeStall, ReportDiagnostic);
        }

        public int Read(byte[] buffer)
        {
            if (!IsOpen) return 0;
            int available = port.BytesToRead;
            if (available <= 0) return 0;
            return port.Read(buffer, 0, Math.Min(available, buffer.Length));
        }

        /// <summary>Queues the data and returns at once. A failed or stalled write shows up in <see cref="IsOpen"/>.</summary>
        public void Write(byte[] data)
        {
            if (port is null) throw new InvalidOperationException("Port is not open");
            writer.Write(data);
        }

        /// <summary>
        /// Sends what is still queued and closes the port. It never throws and waits for at most <c>CloseWaitMs</c> of the
        /// device file; a port that is still held then is closed in the background.
        /// </summary>
        public void Close()
        {
            if (writer is null) return;

            var closing = writer;
            writer = null;
            port = null;
            if (closing.Close(this.closeWait)) return;

            blockedWriter = closing;
            ReportDiagnostic($"{this.portName} is still held by a command it did not accept; it is closed in the background.");
        }

        public void Dispose() => Close();

        // Never throws: it is called from error paths, where a second exception would hide the first.
        private void ReportDiagnostic(string text)
        {
            try
            {
                this.diagnostic?.Invoke(text);
            }
            catch (Exception)
            {
                // The subscriber failed; there is nowhere left to report that.
            }
        }
    }
}
