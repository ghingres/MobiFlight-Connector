using System.Text;
using MobiFlightCpFlight.Session;

namespace MobiFlightCpFlight.Tests.Mocks
{
    /// <summary>Fake port: tests queue panel output with Receive(), and read back what the host wrote.</summary>
    internal sealed class ScriptedCpFlightTransport : ICpFlightTransport
    {
        private readonly Queue<byte[]> incoming = new();

        /// <summary>Everything the host wrote, one entry per write (NUL shown as \0).</summary>
        public List<string> Written { get; } = new();
        public bool IsOpen { get; private set; }
        public int OpenCount { get; private set; }
        public bool ThrowOnOpen { get; set; }
        /// <summary>When set, Open throws this exception (for the failures that are not "port in use").</summary>
        public Exception OpenError { get; set; }
        public bool ThrowOnWrite { get; set; }

        /// <summary>Queues panel text; each argument becomes one NUL-terminated message, delivered in a single read.</summary>
        public void Receive(params string[] messages)
        {
            var sb = new StringBuilder();
            foreach (var m in messages) sb.Append(m).Append('\0');
            incoming.Enqueue(Encoding.ASCII.GetBytes(sb.ToString()));
        }

        /// <summary>Queues raw bytes (to test messages split across reads).</summary>
        public void ReceiveRaw(string text) => incoming.Enqueue(Encoding.ASCII.GetBytes(text));

        /// <summary>Simulates pulling the USB cable: the port closes by itself.</summary>
        public void Unplug() => IsOpen = false;

        public void Open()
        {
            if (OpenError is not null) throw OpenError;
            if (ThrowOnOpen) throw new UnauthorizedAccessException("Access to the path 'COM5' is denied.");
            IsOpen = true;
            OpenCount++;
        }

        public int Read(byte[] buffer)
        {
            if (incoming.Count == 0) return 0;
            var chunk = incoming.Dequeue();
            Array.Copy(chunk, buffer, chunk.Length);
            return chunk.Length;
        }

        public void Write(byte[] data)
        {
            if (ThrowOnWrite) throw new IOException("unplugged");
            Written.Add(Encoding.ASCII.GetString(data).Replace("\0", "\\0"));
        }

        public void Close() => IsOpen = false;

        public void Dispose() => IsOpen = false;
    }

    internal sealed class FakeClock
    {
        public DateTime Now { get; private set; } = new DateTime(2026, 10, 25, 12, 0, 0, DateTimeKind.Utc);

        public void AdvanceMs(int ms) => Now = Now.AddMilliseconds(ms);

        public DateTime Read() => Now;
    }
}
