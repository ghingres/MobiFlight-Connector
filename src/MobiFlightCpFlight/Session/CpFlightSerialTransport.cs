using System;
using System.IO.Ports;
using System.Threading;
using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Session
{
    public sealed class CpFlightSerialTransport : ICpFlightTransport
    {
        private readonly string portName;
        private readonly int baudRate;
        private readonly Action<string> diagnostic;
        private SerialPort port;

        /// <param name="portName">Windows name of the serial port, for example COM3.</param>
        /// <param name="diagnostic">Receives a note when closing the port failed, which is normal after the cable was pulled. Optional.</param>
        /// <param name="baudRate">The baud rate of the model, from the family catalogue. Defaults to the MCP737 rate.</param>
        public CpFlightSerialTransport(string portName, Action<string> diagnostic = null, int baudRate = CpFlightFamilyModel.DefaultBaudRate)
        {
            this.portName = portName;
            this.diagnostic = diagnostic;
            this.baudRate = baudRate;
        }

        /// <summary>How often <see cref="Open"/> tries a port that Windows reports as busy, the first try included.</summary>
        public const int OpenAttempts = 3;

        /// <summary>How long <see cref="Open"/> waits before it tries a busy port again.</summary>
        public static readonly TimeSpan OpenRetryDelay = TimeSpan.FromMilliseconds(200);

        public bool IsOpen => port is not null && port.IsOpen;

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
            // A port left over from an unplugged device cannot be reopened.
            port?.Dispose();
            port = new SerialPort(this.portName, baudRate, Parity.None, 8, StopBits.One)
            {
                DtrEnable = false,   // DTR and RTS stay low: the panel does not need them
                RtsEnable = false,
                ReadTimeout = 50,
                WriteTimeout = 500,
            };
            port.Open();
        }

        public int Read(byte[] buffer)
        {
            if (!IsOpen) return 0;
            int available = port.BytesToRead;
            if (available <= 0) return 0;
            return port.Read(buffer, 0, Math.Min(available, buffer.Length));
        }

        public void Write(byte[] data)
        {
            if (!IsOpen) throw new InvalidOperationException("Port is not open");
            port.Write(data, 0, data.Length);
        }

        public void Close()
        {
            try
            {
                if (port is not null && port.IsOpen) port.Close();
            }
            catch (Exception ex)
            {
                // Closing never throws to the caller: the usual cause is a device that was unplugged, so there is nothing
                // left to close. The reason is passed on so that an unusual failure still shows up in the log.
                ReportDiagnostic($"Closing {this.portName} failed ({ex.GetType().Name}: {ex.Message}); the port is treated as closed.");
            }
        }

        public void Dispose()
        {
            Close();

            try
            {
                port?.Dispose();
            }
            catch (Exception ex)
            {
                // Same as Close: a port that vanished with its USB device may refuse to dispose.
                ReportDiagnostic($"Disposing {this.portName} failed ({ex.GetType().Name}: {ex.Message}).");
            }

            port = null;
        }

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
