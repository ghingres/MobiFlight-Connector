using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Checks the rules of the screen, lamp and message entries of an Ethernet CDU that the JSON schema cannot express,
    /// because they span entries or follow from MobiFlight's page format.
    /// </summary>
    internal static class CpFlightCduValidator
    {
        // One character is one byte on the wire.
        private const char LastByteCharacter = '\u00FF';

        /// <summary>Returns one readable sentence per problem; an empty list means the CDU can be used.</summary>
        public static List<string> Validate(CpFlightCduInfo cdu, IReadOnlyList<CpFlightKeyInfo> keys, IReadOnlyList<CpFlightOutputInfo> outputs)
        {
            ArgumentNullException.ThrowIfNull(cdu);

            List<string> problems = [];
            ValidateAreas(problems, cdu.Screen);
            ValidateCodes(problems, "size", CpFlightCduPage.SizeNumbers, cdu.Screen.Sizes);
            ValidateCodes(problems, "colour", CpFlightCduPage.ColourLetters, cdu.Screen.Colours);
            ValidateCharacters(problems, cdu);
            ValidateLamps(problems, cdu.Lamps, outputs);
            ValidateTexts(problems, cdu);

            // The decoder skips these characters, so a key message that starts with one would never be found.
            foreach (var command in keys.SelectMany(key => new[] { key.Command, key.ReleaseCommand })
                .Where(command => command is not null && cdu.Messages.IgnoreReceived.Contains(command[0])))
            {
                problems.Add($"The key command '{command}' starts with a character of IgnoreReceived.");
            }

            return problems;
        }

        private static void ValidateAreas(List<string> problems, CpFlightCduScreenInfo screen)
        {
            var rows = screen.Areas.SelectMany(area => Enumerable.Range(area.FirstRow, Math.Max(0, area.LastRow - area.FirstRow + 1))).Order();
            if (!rows.SequenceEqual(Enumerable.Range(1, CpFlightCduPage.Rows)))
            {
                problems.Add($"The Areas of the Screen must cover the rows 1 to {CpFlightCduPage.Rows} exactly once.");
            }
        }

        private static void ValidateCodes(List<string> problems, string what, string expected, IReadOnlyList<CpFlightCduCode> codes)
        {
            if (!codes.Select(code => code.MobiFlight).Order(StringComparer.Ordinal).SequenceEqual(expected.Select(character => character.ToString()).Order(StringComparer.Ordinal)))
            {
                problems.Add($"The Screen needs every {what} of MobiFlight exactly once: {string.Join(", ", expected.ToCharArray())}.");
            }

            // The first character of a code cannot be shown as text any more, so a letter would disappear from every page.
            foreach (var code in codes.Where(code => char.IsAsciiLetterOrDigit(code.Send[0]) || code.Send[0] == ' '))
            {
                problems.Add($"The code '{code.Send}' of the {what} {code.Name} must not start with a letter, a digit or a space.");
            }
        }

        private static void ValidateCharacters(List<string> problems, CpFlightCduInfo cdu)
        {
            foreach (var duplicate in cdu.Screen.CharacterNames.GroupBy(entry => entry.MobiFlight).Where(group => group.Count() > 1))
            {
                problems.Add($"The Characters of the Screen list '{duplicate.Key}' {duplicate.Count()} times.");
            }

            if (!cdu.Screen.Colours.Any(colour => colour.Send == cdu.Screen.UnknownColour))
            {
                problems.Add($"The UnknownColour '{cdu.Screen.UnknownColour}' is not the Send of any colour.");
            }

            if (CpFlightCduFrameBuilder.FindReservedCharacters(cdu.Messages, cdu.Screen).Contains(cdu.Screen.UnknownCharacter))
            {
                problems.Add($"The UnknownCharacter '{cdu.Screen.UnknownCharacter}' has a meaning of its own in a message.");
            }
        }

        private static void ValidateLamps(List<string> problems, CpFlightCduLampsInfo lamps, IReadOnlyList<CpFlightOutputInfo> outputs)
        {
            if (!lamps.Command.Contains(CpFlightCduLampsInfo.LampsMark, StringComparison.Ordinal))
            {
                problems.Add($"The Command of the Lamps must contain {CpFlightCduLampsInfo.LampsMark}.");
            }

            if (lamps.On == lamps.Off) problems.Add("On and Off of the Lamps are the same.");

            if (!lamps.Positions.Select(lamp => lamp.Position).SequenceEqual(Enumerable.Range(1, lamps.Positions.Count)))
            {
                problems.Add("The Positions of the Lamps must count from 1 without a gap or a duplicate.");
            }

            foreach (var duplicate in lamps.Positions.Select(lamp => lamp.Id).Concat(outputs.Select(output => output.Id)).GroupBy(id => id).Where(group => group.Count() > 1))
            {
                problems.Add($"Duplicate output id {duplicate.Key}: every lamp and output needs its own.");
            }
        }

        // A text that contains the start or the end of a message would cut the message in two.
        private static void ValidateTexts(List<string> problems, CpFlightCduInfo cdu)
        {
            var screen = cdu.Screen;
            string[] texts =
            [
                .. cdu.Messages.OnConnect, .. screen.Areas.Select(area => area.Command), screen.RowStart, screen.RowEnd,
                .. screen.Sizes.Concat(screen.Colours).Concat(screen.CharacterNames).Select(code => code.Send),
                cdu.Lamps.Command, cdu.Lamps.On, cdu.Lamps.Off
            ];

            var frameCharacters = (cdu.Messages.Start + cdu.Messages.End).ToHashSet();
            foreach (var text in texts.Distinct().Where(text => text.Any(frameCharacters.Contains)))
            {
                problems.Add($"The text '{text}' contains a character that starts or ends a message.");
            }

            foreach (var text in texts.Append(cdu.Messages.Start).Append(cdu.Messages.End).Append(screen.UnknownCharacter.ToString())
                .Distinct().Where(text => text.Any(character => character > LastByteCharacter)))
            {
                problems.Add($"The text '{text}' has a character above U+00FF; the CDU is sent one byte for each character.");
            }
        }
    }
}
