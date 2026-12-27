using System.Collections.Generic;
using System.Text;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Splits the panel's byte stream into messages on 0x00. The panel may split a message across reads
    /// ("K" then "020") or batch several in one read ("CPF\0CPMCP737EL116\0"), so only the NUL terminator counts.
    /// Frames longer than <see cref="MaxFrame"/> are dropped up to the next NUL.
    /// </summary>
    public sealed class CpFlightFrameDecoder
    {
        /// <summary>
        /// The longest message accepted, in bytes. The longest real message is the <c>MOD485</c> line of a large panel
        /// chain: a chain with every module is about 120 bytes and lists of 25 modules are known, so 64 bytes (the
        /// earlier limit) silently dropped the module list of a big chain. 512 leaves plenty of room and still stops
        /// a stream without NUL bytes from filling the memory.
        /// </summary>
        public const int MaxFrame = 512;
        private readonly List<byte> buffer = [];
        private bool overflow;

        public IList<string> Feed(byte[] data, int count)
        {
            List<string> frames = [];
            for (int i = 0; i < count; i++)
            {
                byte b = data[i];
                if (b == 0x00)
                {
                    if (!overflow && buffer.Count > 0)
                        frames.Add(Encoding.ASCII.GetString(buffer.ToArray()));
                    buffer.Clear();
                    overflow = false;
                }
                else if (!overflow)
                {
                    if (buffer.Count < MaxFrame) buffer.Add(b);
                    else { buffer.Clear(); overflow = true; }
                }
            }
            return frames;
        }

        public void Reset()
        {
            buffer.Clear();
            overflow = false;
        }
    }
}
