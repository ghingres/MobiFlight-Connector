using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Builds the messages for the screen and the lamps of an Ethernet CDU from the texts of its device file. Pure: it sends
    /// nothing and remembers only which unknown colours and characters it met.
    /// <para>
    /// Every character of a message is one byte on the wire (Latin-1), so a message can be compared and tested as a text.
    /// Not thread safe.
    /// </para>
    /// </summary>
    public sealed class CpFlightCduFrameBuilder
    {
        private readonly CpFlightCduInfo cdu;
        private readonly Dictionary<char, string> colourCodes;
        private readonly Dictionary<int, string> sizeCodes;
        private readonly HashSet<char> reservedCharacters;
        private readonly HashSet<char> reportedCharacters = [];
        private readonly HashSet<char> reportedColours = [];

        // The size and colour that RowStart leaves the CDU in; null when it sets none.
        private readonly string sizeAtRowStart;
        private readonly string colourAtRowStart;

        /// <summary>Raised once for every colour or character of a page that the device file does not list, with a readable sentence.</summary>
        public event EventHandler<string> UnknownFound;

        public CpFlightCduFrameBuilder(CpFlightCduInfo cdu)
        {
            ArgumentNullException.ThrowIfNull(cdu);

            this.cdu = cdu;
            colourCodes = cdu.Screen.Colours.ToDictionary(colour => colour.MobiFlight[0], colour => colour.Send);
            sizeCodes = cdu.Screen.Sizes.ToDictionary(size => size.MobiFlight[0] - '0', size => size.Send);
            reservedCharacters = FindReservedCharacters(cdu.Messages, cdu.Screen);
            sizeAtRowStart = LastCodeIn(cdu.Screen.RowStart, sizeCodes.Values);
            colourAtRowStart = LastCodeIn(cdu.Screen.RowStart, colourCodes.Values);
        }

        /// <summary>
        /// The characters that must not appear in the text of a page, because the CDU would read them as the start of a code
        /// or as the start or end of a message.
        /// </summary>
        public static HashSet<char> FindReservedCharacters(CpFlightCduMessages messages, CpFlightCduScreenInfo screen)
        {
            ArgumentNullException.ThrowIfNull(messages);
            ArgumentNullException.ThrowIfNull(screen);

            return
            [
                .. messages.Start,
                .. messages.End,
                .. screen.Sizes.Concat(screen.Colours).Where(code => code.Send.Length > 0).Select(code => code.Send[0])
            ];
        }

        /// <summary>The messages to send once after the connection was made.</summary>
        public IEnumerable<string> BuildConnectMessages() => cdu.Messages.OnConnect.Select(Wrap);

        /// <summary>The message that writes one area of the screen.</summary>
        public string BuildArea(CpFlightCduArea area, CpFlightCduPage page)
        {
            ArgumentNullException.ThrowIfNull(area);
            ArgumentNullException.ThrowIfNull(page);

            var text = new StringBuilder(area.Command);
            for (var row = area.FirstRow; row <= area.LastRow; row++)
            {
                AppendRow(text, page.Row(row));
            }

            return Wrap(text.ToString());
        }

        /// <summary>The message that sets every lamp.</summary>
        /// <param name="isOn">Says for a lamp whether it is on.</param>
        public string BuildLamps(Func<CpFlightCduLamp, bool> isOn)
        {
            ArgumentNullException.ThrowIfNull(isOn);

            var states = string.Concat(cdu.Lamps.Positions.Select(lamp => isOn(lamp) ? cdu.Lamps.On : cdu.Lamps.Off));
            return Wrap(cdu.Lamps.Command.Replace(CpFlightCduLampsInfo.LampsMark, states));
        }

        /// <summary>The bytes of a message.</summary>
        public static byte[] ToBytes(string message) => Encoding.Latin1.GetBytes(message);

        private string Wrap(string message) => cdu.Messages.Start + message + cdu.Messages.End;

        // A code is only sent when it differs from the one before. An empty cell needs none, because a space has no colour.
        private void AppendRow(StringBuilder text, ReadOnlySpan<CpFlightCduCell> cells)
        {
            text.Append(cdu.Screen.RowStart);
            var currentSize = sizeAtRowStart;
            var currentColour = colourAtRowStart;

            foreach (var cell in cells)
            {
                var character = ToCduCharacter(cell.Character);
                if (character != ' ')
                {
                    var size = sizeCodes[cell.Size];
                    if (size != currentSize) text.Append(currentSize = size);

                    var colour = ToColourCode(cell.Colour);
                    if (colour != currentColour) text.Append(currentColour = colour);
                }

                text.Append(character);
            }

            text.Append(cdu.Screen.RowEnd);
        }

        private string ToColourCode(char colour)
        {
            if (colourCodes.TryGetValue(colour, out var code)) return code;

            if (reportedColours.Add(colour))
                UnknownFound?.Invoke(this, $"The colour '{colour}' is not in the Colours of the device file; the UnknownColour is used.");
            return cdu.Screen.UnknownColour;
        }

        private char ToCduCharacter(char character)
        {
            if (cdu.Screen.Characters.TryGetValue(character, out var sent)) return sent;

            var isPlain = character is >= ' ' and <= '~';
            if (isPlain && !reservedCharacters.Contains(character)) return character;

            if (reportedCharacters.Add(character))
                UnknownFound?.Invoke(this, $"The character '{character}' (U+{(int)character:X4}) cannot be shown; the UnknownCharacter is used. If the CDU has it, add it to the Characters of the device file.");
            return cdu.Screen.UnknownCharacter;
        }

        // The code that comes last in a text, or null when it has none of them.
        private static string LastCodeIn(string text, IEnumerable<string> codes)
            => codes.Distinct().Where(code => text.Contains(code, StringComparison.Ordinal))
                .MaxBy(code => text.LastIndexOf(code, StringComparison.Ordinal));
    }
}
