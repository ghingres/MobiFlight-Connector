using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;

namespace MobiFlightCpFlight.Session
{
    /// <summary>
    /// Writes to one open serial port on a thread of its own, in the order the commands were given, and closes the port
    /// at the end. A USB serial driver can hold a write for many seconds and ignore the write timeout; on this thread
    /// that delays nobody. A write that takes longer than the stall limit counts as a lost connection.
    /// <para>
    /// The thread is a background thread, so a write that never ends does not keep the program running.
    /// </para>
    /// </summary>
    internal sealed class CpFlightSerialWriter
    {
        // The value of writeStartedAt while no write is running.
        private const long NotWriting = -1;

        private readonly ICpFlightSerialPort port;
        private readonly long stallLimitMs;
        private readonly Func<long> clockMs;
        private readonly Action<string> report;
        private readonly BlockingCollection<byte[]> queue = [];
        private readonly Thread thread;

        // Written by the writer thread, read by the owner.
        private long writeStartedAt = NotWriting;
        private volatile string failure;

        // True once the commands that still wait must not be sent any more.
        private volatile bool isAbandoned;

        /// <param name="port">The open port. This object closes it, see <see cref="Close"/>.</param>
        /// <param name="stallLimit">How long one write may take before the port counts as stalled.</param>
        /// <param name="report">Receives a note when closing the port failed. Must not throw.</param>
        /// <param name="clockMs">A running clock in milliseconds, replaced by a fake one in tests.</param>
        public CpFlightSerialWriter(ICpFlightSerialPort port, TimeSpan stallLimit, Action<string> report, Func<long> clockMs = null)
        {
            this.port = port;
            this.stallLimitMs = (long)stallLimit.TotalMilliseconds;
            this.report = report;
            this.clockMs = clockMs ?? (() => Environment.TickCount64);
            thread = new Thread(Run) { IsBackground = true, Name = "CPFlight serial writer" };
            thread.Start();
        }

        /// <summary>Why the port cannot be used any more (a write failed or stalled), or null while all is well. It never recovers.</summary>
        public string Failure
        {
            get
            {
                if (failure is not null) return failure;

                var startedAt = Interlocked.Read(ref writeStartedAt);
                if (startedAt == NotWriting || clockMs() - startedAt < stallLimitMs) return null;

                isAbandoned = true;
                failure = $"the port did not accept a command within {stallLimitMs} ms";
                return failure;
            }
        }

        /// <summary>True when the thread has ended, and with it the port is closed.</summary>
        public bool IsFinished => !thread.IsAlive;

        /// <summary>Queues a command and returns at once. Throws <see cref="IOException"/> when an earlier write failed or stalled.</summary>
        public void Write(byte[] data)
        {
            if (Failure is string reason) throw new IOException(reason);

            queue.Add(data);
        }

        /// <summary>
        /// Sends what is still queued, closes the port, and waits for that for at most <paramref name="wait"/>. After that
        /// the queued commands are dropped and the thread closes the port by itself, as soon as the driver lets go of it.
        /// </summary>
        /// <returns>False when the port is still held by a write.</returns>
        public bool Close(TimeSpan wait)
        {
            queue.CompleteAdding();
            // A port that already failed is not worth waiting for: the caller may be the window's own thread.
            var isClosed = thread.Join(Failure is null ? wait : TimeSpan.Zero);
            if (!isClosed) isAbandoned = true;
            return isClosed;
        }

        private void Run()
        {
            foreach (var data in queue.GetConsumingEnumerable())
            {
                if (isAbandoned) continue;

                try
                {
                    Interlocked.Exchange(ref writeStartedAt, clockMs());
                    port.Write(data, 0, data.Length);
                }
                catch (Exception ex)
                {
                    // The owner sees the reason on its next poll or write, and logs it.
                    isAbandoned = true;
                    failure ??= $"{ex.GetType().Name}: {ex.Message}";
                }
                finally
                {
                    Interlocked.Exchange(ref writeStartedAt, NotWriting);
                }
            }

            try
            {
                port.Dispose();
            }
            catch (Exception ex)
            {
                // The usual cause is a device that was unplugged, so there is nothing left to close.
                report($"Closing the port failed ({ex.GetType().Name}: {ex.Message}); it is treated as closed.");
            }
        }
    }
}
