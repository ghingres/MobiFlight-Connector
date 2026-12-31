using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MobiFlightCpFlight.Values;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>What a value is, which decides how the number in its message is read and written.</summary>
    public enum CpFlightValueKind
    {
        /// <summary>
        /// A NAV frequency in MHz. The message has the four digits after the leading 1 as binary coded decimal, written as a
        /// decimal number: 114.20 is 0x1420, which is sent as 5152.
        /// </summary>
        NavFrequency,

        /// <summary>
        /// A COM frequency in MHz, sent like a NAV frequency. The panel leaves the third decimal out, which the 25 kHz
        /// channels give back: 0x2322, sent as 08994, is 123.225.
        /// </summary>
        ComFrequency,

        /// <summary>
        /// An ADF frequency in kHz, split over two messages. The first has the thousands in its high byte and the tenths in its
        /// low byte, the second the three digits between them as binary coded decimal: 1232.7 is 0x0107 and 0x0232, sent as
        /// 263 and 0562.
        /// </summary>
        AdfFrequency,

        /// <summary>
        /// A transponder code: four digits from 0 to 7, sent as binary coded decimal. 1200 is 0x1200, sent as 04608. A config
        /// gets it as a number, so 0021 is 21.
        /// </summary>
        TransponderCode,

        /// <summary>
        /// A number after a text command, for example HF1A1234. It is given to a config as the panel sends it, because CPFlight's
        /// list does not say what the digits mean. The panel only sends it.
        /// </summary>
        PlainNumber
    }

    /// <summary>One command of a value, taken apart: the offset and the size in bytes that are written in it, when it has them.</summary>
    public sealed class CpFlightValuePart
    {
        // "E0", four hex digits and the size.
        private const int OffsetCommandLength = 7;

        /// <summary>The command, for example "E003502". The number follows it.</summary>
        public string Command { get; }

        /// <summary>True for a command with an offset ("E003502"), false for a text ("HF1A"). Without one, <see cref="Offset"/> and <see cref="Size"/> are 0.</summary>
        public bool IsOffset { get; }

        /// <summary>The FSUIPC style offset, for example 0x0350.</summary>
        public int Offset { get; }

        /// <summary>The size in bytes: 1, 2 or 4.</summary>
        public int Size { get; }

        /// <summary>How the raw number at the offset is to be read.</summary>
        public CpFlightValueEncoding Encoding { get; }

        /// <param name="command">"E0", the offset as four hex digits and the size as one digit, or any other text. The schema checks the form.</param>
        /// <param name="encoding">How the raw number is to be read.</param>
        public CpFlightValuePart(string command, CpFlightValueEncoding encoding)
        {
            ArgumentNullException.ThrowIfNull(command);

            Command = command;
            Encoding = encoding;

            IsOffset = command.Length == OffsetCommandLength && command.StartsWith("E0", StringComparison.Ordinal) && command[6] is ('1' or '2' or '4')
                && int.TryParse(command.AsSpan(2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
            if (!IsOffset) return;

            Offset = int.Parse(command.AsSpan(2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            Size = command[6] - '0';
        }
    }

    /// <summary>
    /// A finished value a module sends in one go, as a device file describes it in its "Values" section: the user dials a
    /// frequency on the radio, and the panel sends it when the button is pressed. In MobiFlight it is an axis that gives the
    /// value. When the panel accepts the value as well, a config can also write it, like a display window.
    /// </summary>
    public sealed class CpFlightValueInfo
    {
        /// <summary>Unique name inside the device file. For a writable value it is also the address of the display in MobiFlight.</summary>
        public string Id { get; }

        /// <summary>The name shown to the user.</summary>
        public string Label { get; }

        /// <summary>What the value is.</summary>
        public CpFlightValueKind Kind { get; }

        /// <summary>The axis id in the joystick definition.</summary>
        public int AxisId { get; }

        /// <summary>True when a config can send the value to the panel.</summary>
        public bool Writable { get; }

        /// <summary>The lowest value that is sent to the panel.</summary>
        public double Min { get; }

        /// <summary>The highest value that is sent to the panel.</summary>
        public double Max { get; }

        /// <summary>Optional longer explanation, shown in the generated documentation.</summary>
        public string Description { get; }

        /// <summary>
        /// The values the guided checklist asks the owner to set on the panel, in this order, for example "110.30". Empty when
        /// any value will do.
        /// </summary>
        public IReadOnlyList<string> TestValues { get; }

        /// <summary>The commands that make up the value. Never empty.</summary>
        public IReadOnlyList<CpFlightValuePart> Parts { get; }

        /// <summary>The first command, by which the program refers to the value.</summary>
        public string Command => Parts[0].Command;

        public CpFlightValueInfo(string id, string label, CpFlightValueKind kind, int axisId, IEnumerable<string> commands,
            bool writable = false, double min = 0, double max = 0, string description = "",
            IEnumerable<string> testValues = null)
        {
            ArgumentNullException.ThrowIfNull(id);
            ArgumentNullException.ThrowIfNull(commands);

            Id = id;
            Label = label ?? id;
            Kind = kind;
            AxisId = axisId;
            Writable = writable;
            Min = min;
            Max = max;
            Description = description ?? string.Empty;
            TestValues = (testValues ?? []).ToList();
            Parts = commands.Select(command => new CpFlightValuePart(command, CpFlightValueFormatter.EncodingOf(kind))).ToList();

            if (Parts.Count == 0)
            {
                throw new ArgumentException($"The value '{id}' needs at least one command.", nameof(commands));
            }
        }
    }
}
