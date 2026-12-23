using System;

namespace MobiFlightCpFlight.Session
{
    /// <summary>The serial port as the session sees it. Real implementation: <see cref="CpFlightSerialTransport"/>.</summary>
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

        /// <summary>
        /// The failure text when the connection goes away while a session runs. Each transport says what its user can
        /// check: a serial port blames the USB cable, a TCP/IP connection blames the panel, cable or network.
        /// </summary>
        string ClosedMessage => "The serial port closed (USB cable unplugged?).";

        /// <summary>The failure text when the panel never answers Q001.</summary>
        string NoAnswerMessage => "No answer to Q001 - not a CPFlight panel, or the port is owned by another program.";
    }
}
