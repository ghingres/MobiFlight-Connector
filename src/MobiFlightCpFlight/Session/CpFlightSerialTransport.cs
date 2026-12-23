using System;
using System.IO.Ports;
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

        public bool IsOpen => port is not null && port.IsOpen;

        public void Open()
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
