using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MobiFlightUnitTests.MobiFlight.Joysticks.CpFlight
{
    /// <summary>Fake serial port: tests queue panel output and read back what the host wrote.</summary>
    internal sealed class CpFlightFakePort : ICpFlightTransport
    {
        private readonly Queue<byte[]> incoming = new();

        public List<string> Written { get; } = new();
        public bool IsOpen { get; private set; }
        public int OpenCount { get; private set; }
        /// <summary>When set, Dispose throws, as a serial port does when its USB device vanished.</summary>
        public bool ThrowOnDispose { get; set; }

        public void Receive(params string[] messages)
        {
            var sb = new StringBuilder();
            foreach (var m in messages) sb.Append(m).Append('\0');
            incoming.Enqueue(Encoding.ASCII.GetBytes(sb.ToString()));
        }

        public void Unplug() => IsOpen = false;

        public void Open()
        {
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

        public void Write(byte[] data) => Written.Add(Encoding.ASCII.GetString(data).Replace("\0", "\\0"));

        public void Close() => IsOpen = false;

        public void Dispose()
        {
            IsOpen = false;
            if (ThrowOnDispose) throw new IOException("The port no longer exists.");
        }
    }
}
