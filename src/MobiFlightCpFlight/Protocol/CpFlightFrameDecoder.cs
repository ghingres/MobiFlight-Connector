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
        public const int MaxFrame = 64;
        private readonly List<byte> _buffer = new List<byte>();
        private bool _overflow;

        public IList<string> Feed(byte[] data, int count)
        {
            var frames = new List<string>();
            for (int i = 0; i < count; i++)
            {
                byte b = data[i];
                if (b == 0x00)
                {
                    if (!_overflow && _buffer.Count > 0)
                        frames.Add(Encoding.ASCII.GetString(_buffer.ToArray()));
                    _buffer.Clear();
                    _overflow = false;
                }
                else if (!_overflow)
                {
                    if (_buffer.Count < MaxFrame) _buffer.Add(b);
                    else { _buffer.Clear(); _overflow = true; }
                }
            }
            return frames;
        }

        public void Reset()
        {
            _buffer.Clear();
            _overflow = false;
        }
    }
}
