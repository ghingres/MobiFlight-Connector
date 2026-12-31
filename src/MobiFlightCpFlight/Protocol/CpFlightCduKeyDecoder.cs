using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>A piece of what a CDU sent.</summary>
    /// <param name="Text">A complete key command, or a text that is none.</param>
    /// <param name="IsKey">True for a key command.</param>
    public readonly record struct CpFlightCduReceived(string Text, bool IsKey);

    /// <summary>
    /// Finds the key messages in the bytes an Ethernet CDU sends. CPFlight documents the key messages but not what is around
    /// them on the network, so nothing is assumed about it: a known key message is found wherever it stands, the characters
    /// that only wrap messages are skipped, and everything else is given back as unknown, so it can be logged and learned
    /// from. A message may be split over several reads. Not thread safe.
    /// </summary>
    public sealed class CpFlightCduKeyDecoder
    {
        private readonly string[] commands;
        private readonly HashSet<char> ignored;
        private string pending = string.Empty;

        /// <param name="commands">Every key message to look for, those of the other side included.</param>
        /// <param name="ignoreReceived">The characters to skip between messages.</param>
        public CpFlightCduKeyDecoder(IEnumerable<string> commands, string ignoreReceived)
        {
            ArgumentNullException.ThrowIfNull(commands);

            // The longest first, in case one message is the start of another.
            this.commands = commands.Distinct().OrderByDescending(command => command.Length).ToArray();
            ignored = [.. ignoreReceived ?? string.Empty];
        }

        /// <summary>Forgets an unfinished message. Call it when the connection is made again.</summary>
        public void Reset() => pending = string.Empty;

        /// <summary>Reads the first <paramref name="count"/> bytes and returns what they contain, in order.</summary>
        public List<CpFlightCduReceived> Decode(byte[] data, int count)
        {
            ArgumentNullException.ThrowIfNull(data);

            var text = pending + Encoding.Latin1.GetString(data, 0, count);
            List<CpFlightCduReceived> found = [];
            var unknown = new StringBuilder();
            var position = 0;

            void FlushUnknown()
            {
                if (unknown.Length > 0) found.Add(new CpFlightCduReceived(unknown.ToString(), false));
                unknown.Clear();
            }

            while (position < text.Length)
            {
                if (ignored.Contains(text[position]))
                {
                    FlushUnknown();
                    position++;
                    continue;
                }

                var rest = text.AsSpan(position);
                var command = FindCommandAtStart(rest);
                if (command is not null)
                {
                    FlushUnknown();
                    found.Add(new CpFlightCduReceived(command, true));
                    position += command.Length;
                    continue;
                }

                if (IsStartOfACommand(rest)) break;

                unknown.Append(text[position]);
                position++;
            }

            FlushUnknown();
            pending = text[position..];
            return found;
        }

        private string FindCommandAtStart(ReadOnlySpan<char> text)
        {
            foreach (var command in commands)
            {
                if (text.StartsWith(command, StringComparison.Ordinal)) return command;
            }

            return null;
        }

        private bool IsStartOfACommand(ReadOnlySpan<char> text)
        {
            foreach (var command in commands)
            {
                if (command.AsSpan().StartsWith(text, StringComparison.Ordinal)) return true;
            }

            return false;
        }
    }
}
