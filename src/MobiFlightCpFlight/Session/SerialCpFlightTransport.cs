using System;
using System.IO.Ports;
using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Session
{
    public sealed class SerialCpFlightTransport : ICpFlightTransport
    {
        private readonly string _portName;
        private SerialPort _port;

        public SerialCpFlightTransport(string portName)
        {
            _portName = portName;
        }

        public bool IsOpen => _port != null && _port.IsOpen;

        public void Open()
        {
            // A port left over from an unplugged device cannot be reopened.
            _port?.Dispose();
            _port = new SerialPort(_portName, Mcp737elProtocol.BaudRate, Parity.None, 8, StopBits.One)
            {
                DtrEnable = false,   // DTR and RTS stay low: the panel does not need them
                RtsEnable = false,
                ReadTimeout = 50,
                WriteTimeout = 500,
            };
            _port.Open();
        }

        public int Read(byte[] buffer)
        {
            if (!IsOpen) return 0;
            int available = _port.BytesToRead;
            if (available <= 0) return 0;
            return _port.Read(buffer, 0, Math.Min(available, buffer.Length));
        }

        public void Write(byte[] data)
        {
            if (!IsOpen) throw new InvalidOperationException("Port is not open");
            _port.Write(data, 0, data.Length);
        }

        public void Close()
        {
            try
            {
                if (_port != null && _port.IsOpen) _port.Close();
            }
            catch (Exception)
            {
                // the device was unplugged; nothing left to close
            }
        }

        public void Dispose()
        {
            Close();
            _port?.Dispose();
            _port = null;
        }
    }
}
