using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// What the device file of an Ethernet CDU says besides its keys: the side it is used on, how a message is wrapped, and
    /// how the screen and the lamps are written. Every text on the wire comes from the file; the code only knows the method.
    /// </summary>
    public sealed class CpFlightCduInfo
    {
        /// <summary>The side (captain or first officer) this description was read for.</summary>
        public CpFlightCduSide Side { get; }

        /// <summary>How a message is wrapped.</summary>
        public CpFlightCduMessages Messages { get; }

        /// <summary>How the screen is written.</summary>
        public CpFlightCduScreenInfo Screen { get; }

        /// <summary>How the lamps are written.</summary>
        public CpFlightCduLampsInfo Lamps { get; }

        public CpFlightCduInfo(CpFlightCduSide side, CpFlightCduMessages messages, CpFlightCduScreenInfo screen, CpFlightCduLampsInfo lamps)
        {
            ArgumentNullException.ThrowIfNull(side);
            ArgumentNullException.ThrowIfNull(messages);
            ArgumentNullException.ThrowIfNull(screen);
            ArgumentNullException.ThrowIfNull(lamps);

            Side = side;
            Messages = messages;
            Screen = screen;
            Lamps = lamps;
        }
    }

    /// <summary>One side a CDU can be used on. The user picks it for each CDU, and sets the same side in the menu of the CDU itself.</summary>
    public sealed class CpFlightCduSide
    {
        /// <summary>The short name stored in the settings, for example "CAPT".</summary>
        public string Id { get; }

        /// <summary>The name shown in the dialog.</summary>
        public string Label { get; }

        /// <summary>The path of MobiFlight's page feed for this side, for example "/winwing/cdu-captain".</summary>
        public string PageFeed { get; }

        /// <summary>What the <c>{Name}</c> marks of the file stand for on this side.</summary>
        public IReadOnlyDictionary<string, string> Placeholders { get; }

        public CpFlightCduSide(string id, string label, string pageFeed, IReadOnlyDictionary<string, string> placeholders = null)
        {
            ArgumentException.ThrowIfNullOrEmpty(id);

            Id = id;
            Label = label ?? id;
            PageFeed = pageFeed ?? string.Empty;
            Placeholders = placeholders ?? new Dictionary<string, string>();
        }
    }

    /// <summary>How the messages on the connection of a CDU are wrapped.</summary>
    /// <param name="Start">The text in front of every message to the CDU.</param>
    /// <param name="End">The text behind every message to the CDU.</param>
    /// <param name="OnConnect">The messages sent once after the connection was made, without Start and End.</param>
    /// <param name="IgnoreReceived">Characters around the key messages of the CDU that mean nothing by themselves.</param>
    public sealed record CpFlightCduMessages(string Start, string End, IReadOnlyList<string> OnConnect, string IgnoreReceived);

    /// <summary>Rows of the screen that are written with one message.</summary>
    /// <param name="Name">The name of the area, for the log and the documentation.</param>
    /// <param name="FirstRow">Its first row, counted from 1.</param>
    /// <param name="LastRow">Its last row.</param>
    /// <param name="Command">The start of the message, before the text.</param>
    public sealed record CpFlightCduArea(string Name, int FirstRow, int LastRow, string Command);

    /// <summary>One size or colour of MobiFlight's page format and the code that switches the CDU to it.</summary>
    /// <param name="MobiFlight">The value in the page: 0 or 1 for a size, a letter for a colour.</param>
    /// <param name="Name">The readable name.</param>
    /// <param name="Send">The code sent in front of the first character that has it.</param>
    public sealed record CpFlightCduCode(string MobiFlight, string Name, string Send);

    /// <summary>How a page is written to the screen.</summary>
    public sealed class CpFlightCduScreenInfo
    {
        /// <summary>The areas, in the order they are sent. Together they cover every row once.</summary>
        public IReadOnlyList<CpFlightCduArea> Areas { get; init; } = [];

        /// <summary>The text in front of the characters of every row. The sizes and colours in it count as already set.</summary>
        public string RowStart { get; init; } = string.Empty;

        /// <summary>The text behind the characters of every row.</summary>
        public string RowEnd { get; init; } = string.Empty;

        public IReadOnlyList<CpFlightCduCode> Sizes { get; init; } = [];

        public IReadOnlyList<CpFlightCduCode> Colours { get; init; } = [];

        /// <summary>The colour code for a colour that <see cref="Colours"/> does not list.</summary>
        public string UnknownColour { get; init; } = string.Empty;

        /// <summary>The characters outside plain ASCII that the CDU can show, with the character that is sent for each.</summary>
        public IReadOnlyDictionary<char, char> Characters { get; init; } = new Dictionary<char, char>();

        /// <summary>The entries behind <see cref="Characters"/> with their names, as the file lists them.</summary>
        public IReadOnlyList<CpFlightCduCode> CharacterNames { get; init; } = [];

        /// <summary>What is sent for a character the CDU cannot show, or that would be read as the start of a code or message.</summary>
        public char UnknownCharacter { get; init; } = ' ';
    }

    /// <summary>One lamp of a CDU, a normal output of the controller in MobiFlight.</summary>
    /// <param name="Position">Its place in the message, counted from 1.</param>
    /// <param name="Id">The id and label of the output. Saved configs refer to it.</param>
    /// <param name="Description">What is known about the lamp.</param>
    public sealed record CpFlightCduLamp(int Position, string Id, string Description);

    /// <summary>How the lamps are written: all of them together, in one message.</summary>
    public sealed class CpFlightCduLampsInfo
    {
        /// <summary>The mark in <see cref="Command"/> that is replaced by one text for each lamp.</summary>
        public const string LampsMark = "[Lamps]";

        /// <summary>The message, for example "StLD[Lamps]".</summary>
        public string Command { get; }

        /// <summary>The text of a lamp that is on.</summary>
        public string On { get; }

        /// <summary>The text of a lamp that is off.</summary>
        public string Off { get; }

        /// <summary>The lamps in the order of the message.</summary>
        public IReadOnlyList<CpFlightCduLamp> Positions { get; }

        public CpFlightCduLampsInfo(string command, string on, string off, IEnumerable<CpFlightCduLamp> positions)
        {
            Command = command ?? string.Empty;
            On = on ?? string.Empty;
            Off = off ?? string.Empty;
            Positions = (positions ?? []).OrderBy(lamp => lamp.Position).ToList();
        }
    }
}
