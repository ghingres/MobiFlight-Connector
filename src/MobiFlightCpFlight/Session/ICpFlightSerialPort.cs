using System;
using System.IO.Ports;

namespace MobiFlightCpFlight.Session
{
    /// <summary>The Windows serial port as <see cref="CpFlightSerialTransport"/> uses it, so tests can supply one that blocks.</summary>
    internal interface ICpFlightSerialPort : IDisposable
    {
        bool IsOpen { get; }

        int BytesToRead { get; }

        void Open();

        int Read(byte[] buffer, int offset, int count);

        void Write(byte[] data, int offset, int count);
    }

    /// <summary>The real port: 8N1 with DTR and RTS low, which the panel does not need.</summary>
    internal sealed class CpFlightWindowsSerialPort : SerialPort, ICpFlightSerialPort
    {
        public CpFlightWindowsSerialPort(string portName, int baudRate) : base(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            DtrEnable = false;
            RtsEnable = false;
            ReadTimeout = 50;
            // Not every USB serial driver honours this, which is why CpFlightSerialWriter watches the clock itself.
            WriteTimeout = 500;
        }
    }
}
