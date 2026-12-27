using System;
using System.IO;
using System.Text;

namespace MobiFlightCpFlight.Session
{
    /// <summary>
    /// Writes a capture file: everything a panel and MobiFlight said to each other, with timestamps, plus notes that
    /// say what the owner was doing at the time. Owners of CPFlight devices that the developers do not have switch it on
    /// for their panel, operate the controls and send the file in, so the protocol of that device can be worked out
    /// without owning it.
    /// <para>
    /// What the file contains: a header, one line for every chunk of bytes in each direction (hexadecimal and text),
    /// <c>INFO</c> lines (what the program learned about the panel, for example its model and module list), and
    /// <c>MARK</c> lines (the owner's notes). Times are UTC.
    /// </para>
    /// <para>
    /// What it never contains: the panel's serial number (the text after <c>CHIAVE</c> is replaced by zeroes before
    /// anything is written, also when the number arrives in several pieces), a host name or IP address, a user name or a
    /// folder name. The owner can still read the file before sending it.
    /// </para>
    /// <para>
    /// A capture must never disturb the panel: every failure (the disk is full, the folder cannot be created) is reported
    /// once through the callback and switches the capture off, and no member throws. The file is limited to
    /// <see cref="DefaultMaxBytes"/> by default; when the limit is reached the capture stops with a final line saying so.
    /// All members are thread safe, because the panel is polled on one thread and the owner's notes arrive from another.
    /// </para>
    /// </summary>
    public sealed class CpFlightCaptureWriter : IDisposable
    {
        /// <summary>The default size limit of one capture file, 20 MiB.</summary>
        public const long DefaultMaxBytes = 20L * 1024 * 1024;

        /// <summary>The folder (next to MobiFlight's own log file) that captures are written to.</summary>
        public const string DefaultFolder = "CpFlightCaptures";

        /// <summary>The longest note or info text kept; longer text is cut.</summary>
        public const int MaxTextLength = 300;

        /// <summary>The text that follows this word on the wire is the device's serial number.</summary>
        private const string SerialMarker = "CHIAVE";

        private readonly string folder;
        private readonly Func<DateTime> clock;
        private readonly Action<string> report;
        private readonly long maxBytes;
        private readonly object gate = new();

        // One masker for each direction, because the two byte streams are independent.
        private readonly SerialNumberMasker receivedMasker = new();
        private readonly SerialNumberMasker sentMasker = new();

        private StreamWriter writer;
        private long bytesWritten;
        private bool stopped;
        private bool disposed;

        /// <summary>True while the file is open and lines are still being written.</summary>
        public bool IsActive
        {
            get
            {
                lock (gate)
                {
                    return writer is not null && !stopped && !disposed;
                }
            }
        }

        /// <summary>The full path of the capture file; empty until <see cref="Open"/> succeeded.</summary>
        public string FilePath { get; private set; } = string.Empty;

        /// <param name="folder">The folder to write into. It is created when missing. A relative path is relative to the working folder.</param>
        /// <param name="clock">The current time in UTC; replaced by a fake clock in tests.</param>
        /// <param name="report">
        /// Receives one readable sentence for each event worth a line in MobiFlight's own log (file created, capture
        /// stopped, failure). May be null.
        /// </param>
        /// <param name="maxBytes">The size limit of the file in bytes.</param>
        public CpFlightCaptureWriter(string folder, Func<DateTime> clock, Action<string> report = null, long maxBytes = DefaultMaxBytes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);
            ArgumentNullException.ThrowIfNull(clock);

            this.folder = folder;
            this.clock = clock;
            this.report = report;
            this.maxBytes = maxBytes;
        }

        /// <summary>
        /// Creates the file and writes the header. Call it once, before the first byte is logged.
        /// </summary>
        /// <param name="model">The panel model the owner picked, for example "MCP737PRO". Used in the file name and the header.</param>
        /// <param name="connection">How the panel is connected, for example "serial, 38400 baud" or "TCP/IP". No address.</param>
        /// <param name="appVersion">The MobiFlight version, for the header.</param>
        /// <param name="panelName">
        /// The name the owner gave the panel, for example "CAPT" or "FO". It is added to the file name and the header, so
        /// two panels of one model (two CDUs on TCP/IP, say) can be told apart. The connection text never holds an address,
        /// so the name is the only difference between them. Empty or null leaves it out.
        /// </param>
        /// <returns>False when the file could not be created (reported); the capture is then off.</returns>
        public bool Open(string model, string connection, string appVersion, string panelName = null)
        {
            lock (gate)
            {
                if (disposed || writer is not null) return writer is not null && !stopped;

                try
                {
                    Directory.CreateDirectory(folder);
                    var started = clock();
                    var stream = CreateUniqueFile(model, panelName, started, out var path);
                    writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                    FilePath = Path.GetFullPath(path);

                    WriteRaw("# CPFlight capture, written by MobiFlight " + Clean(appVersion));
                    WriteRaw("# Times are UTC (HH:mm:ss.fff). PANEL->HOST: bytes the panel sent. HOST->PANEL: bytes MobiFlight sent. NUL is shown as \\0.");
                    WriteRaw("# The serial number (the text after CHIAVE) is replaced by zeroes. No host name, IP address, user name or folder is recorded.");
                    WriteRaw("# MARK lines are notes by the owner: they say what was being done with the panel at that moment.");
                    WriteRaw($"# Model: {Clean(model)}   Connection: {Clean(connection)}   Started: {started:yyyy-MM-dd HH:mm:ss}Z");
                    if (!string.IsNullOrWhiteSpace(panelName)) WriteRaw($"# Panel: {Clean(model)} {Clean(panelName)}");

                    // Only the file name goes to the program log: the folder path can contain the user's Windows name.
                    Notify($"CPFlight capture started: {Path.GetFileName(FilePath)}");
                    return true;
                }
                catch (Exception ex)
                {
                    Fail($"CPFlight capture could not be started ({ex.GetType().Name}: {ex.Message}).");
                    return false;
                }
            }
        }

        /// <summary>Logs bytes the panel sent. Does nothing when the capture is not active.</summary>
        public void LogReceived(byte[] buffer, int count) => LogBytes("PANEL->HOST", receivedMasker, buffer, count);

        /// <summary>Logs bytes MobiFlight sent to the panel. Does nothing when the capture is not active.</summary>
        public void LogSent(byte[] data) => LogBytes("HOST->PANEL", sentMasker, data, data?.Length ?? 0);

        /// <summary>
        /// Writes a note from the owner, for example "turned the NAV1 standby knob right three clicks". Line breaks and
        /// other control characters become spaces; the text is cut at <see cref="MaxTextLength"/> characters.
        /// </summary>
        public void Mark(string text) => WriteLine("MARK", Clean(text));

        /// <summary>Writes what the program learned about the panel (model, firmware, module list). Never put a serial number here.</summary>
        public void Info(string text) => WriteLine("INFO", Clean(text));

        /// <summary>Closes the file. Safe to call more than once.</summary>
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;

                try
                {
                    if (writer is not null && !stopped) WriteRaw(Timestamp() + " INFO capture closed");
                }
                catch (Exception)
                {
                    // The file is being closed anyway; there is nothing else to do.
                }

                CloseWriter();
            }
        }

        // One line of bytes: direction, hexadecimal bytes and the same bytes as text.
        private void LogBytes(string direction, SerialNumberMasker masker, byte[] data, int count)
        {
            if (data is null || count <= 0) return;

            lock (gate)
            {
                if (writer is null || stopped || disposed) return;

                try
                {
                    var length = Math.Min(count, data.Length);
                    var masked = masker.Mask(data, length);
                    var hex = new StringBuilder(length * 3);
                    var text = new StringBuilder(length);

                    for (var i = 0; i < masked.Length; i++)
                    {
                        if (i > 0) hex.Append('-');
                        hex.Append(masked[i].ToString("X2"));

                        // NUL ends every message on this wire, so it is shown as \0; other unprintable bytes as a dot.
                        if (masked[i] == 0x00) text.Append("\\0");
                        else text.Append(PrintableChar(masked[i]));
                    }

                    WriteLineLocked(direction, hex + " |" + text + "|");
                }
                catch (Exception ex)
                {
                    Fail($"CPFlight capture stopped ({ex.GetType().Name}: {ex.Message}).");
                }
            }
        }

        private void WriteLine(string kind, string text)
        {
            lock (gate)
            {
                if (writer is null || stopped || disposed) return;

                try
                {
                    WriteLineLocked(kind, text);
                }
                catch (Exception ex)
                {
                    Fail($"CPFlight capture stopped ({ex.GetType().Name}: {ex.Message}).");
                }
            }
        }

        // Writes "time kind text", and stops the capture when the size limit is reached. Called with the lock held.
        private void WriteLineLocked(string kind, string text)
        {
            var line = Timestamp() + " " + kind + " " + text;
            var size = Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;

            if (bytesWritten + size > maxBytes)
            {
                WriteRaw(Timestamp() + " INFO CAPTURE STOPPED: the size limit of " + (maxBytes / 1024) + " KiB was reached.");
                stopped = true;
                Notify($"CPFlight capture stopped: the file reached its size limit ({maxBytes / 1024} KiB). {FilePath}");
                CloseWriter();
                return;
            }

            WriteRaw(line);
        }

        // Called with the lock held.
        private void WriteRaw(string line)
        {
            writer.WriteLine(line);
            bytesWritten += Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
        }

        private string Timestamp() => clock().ToString("HH:mm:ss.fff");

        // Creates the file without overwriting an earlier capture: a second file in the same second gets "_2", "_3", ...
        private FileStream CreateUniqueFile(string model, string panelName, DateTime started, out string path)
        {
            var panelPart = string.IsNullOrWhiteSpace(panelName) ? string.Empty : "-" + SafeFileText(panelName);
            var baseName = $"cpflight-capture_{SafeFileText(model)}{panelPart}_{started:yyyyMMdd_HHmmss}";

            for (var attempt = 1; attempt <= 99; attempt++)
            {
                path = Path.Combine(folder, attempt == 1 ? baseName + ".log" : $"{baseName}_{attempt}.log");
                try
                {
                    return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // The name is taken; try the next one.
                }
            }

            throw new IOException("Too many capture files with the same name.");
        }

        // Called with the lock held.
        private void Fail(string text)
        {
            stopped = true;
            CloseWriter();
            Notify(text);
        }

        // Called with the lock held.
        private void CloseWriter()
        {
            try
            {
                writer?.Dispose();
            }
            catch (Exception)
            {
                // The file could not be closed cleanly (disk full or removed); nothing more can be done for it.
            }
            finally
            {
                writer = null;
            }
        }

        private void Notify(string text)
        {
            if (report is null) return;

            try
            {
                report(text);
            }
            catch (Exception)
            {
                // The report is the last resort: there is nowhere left to report that reporting failed.
            }
        }

        private static char PrintableChar(byte value) => value is >= 0x20 and <= 0x7E ? (char)value : '.';

        // Makes text safe for one line of the file: control characters (line breaks, tabs) become spaces and the text is cut.
        private static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;

            var cleaned = new StringBuilder(Math.Min(text.Length, MaxTextLength));
            foreach (var character in text)
            {
                if (cleaned.Length >= MaxTextLength) break;
                cleaned.Append(char.IsControl(character) ? ' ' : character);
            }

            return cleaned.ToString().Trim();
        }

        private static string SafeFileText(string text)
        {
            var safe = new StringBuilder();
            foreach (var character in text ?? string.Empty)
            {
                safe.Append(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '-');
            }

            return safe.Length == 0 ? "panel" : safe.ToString();
        }

        /// <summary>
        /// Replaces the serial number in a byte stream by zeroes. The serial number follows the letters <c>CHIAVE</c> and ends
        /// at the next NUL byte. It is a small state machine, because the panel's bytes arrive in pieces and the word and
        /// the number may be split between two reads.
        /// </summary>
        private sealed class SerialNumberMasker
        {
            private int matched;
            private bool insideSerial;

            public byte[] Mask(byte[] data, int count)
            {
                var result = new byte[count];

                for (var i = 0; i < count; i++)
                {
                    var current = data[i];

                    if (insideSerial)
                    {
                        if (current == 0x00)
                        {
                            insideSerial = false;
                            matched = 0;
                            result[i] = current;
                        }
                        else
                        {
                            result[i] = (byte)'0';
                        }

                        continue;
                    }

                    result[i] = current;

                    if (current == SerialMarker[matched])
                    {
                        matched++;
                        if (matched == SerialMarker.Length)
                        {
                            insideSerial = true;
                            matched = 0;
                        }
                    }
                    else
                    {
                        matched = current == SerialMarker[0] ? 1 : 0;
                    }
                }

                return result;
            }
        }
    }
}
