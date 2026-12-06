using System;

namespace MobiFlightCpFlight.Session
{
    /// <summary>The serial port as the session sees it. Real implementation: <see cref="SerialCpFlightTransport"/>.</summary>
    public interface ICpFlightTransport : IDisposable
    {
        /// <summary>True while the port is open; turns false by itself when the USB cable is pulled.</summary>
        bool IsOpen { get; }

        /// <summary>
        /// Opens the port at 38400 8N1 with DTR and RTS low.
        /// Throws <see cref="UnauthorizedAccessException"/> if another program owns the port.
        /// </summary>
        void Open();

        /// <summary>Non-blocking: copies up to buffer.Length available bytes, returns how many (0 when none).</summary>
        int Read(byte[] buffer);

        void Write(byte[] data);

        void Close();
    }
}
