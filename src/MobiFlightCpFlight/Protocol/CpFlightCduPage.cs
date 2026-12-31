using Newtonsoft.Json.Linq;
using System;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>One character of a CDU page.</summary>
    /// <param name="Character">The character; a space for an empty cell.</param>
    /// <param name="Colour">The colour letter of MobiFlight's page format, for example 'w'.</param>
    /// <param name="Size">0 for a large character, 1 for a small one.</param>
    public readonly record struct CpFlightCduCell(char Character, char Colour, int Size);

    /// <summary>
    /// A CDU page in the format MobiFlight's aircraft scripts send to every CDU:
    /// <c>{"Target":"Display","Data":[[],["A","w",0],...]}</c> with one entry for each of the 14 × 24 cells, row by row.
    /// </summary>
    public sealed class CpFlightCduPage
    {
        /// <summary>The rows of MobiFlight's page format.</summary>
        public const int Rows = 14;

        /// <summary>The characters in a row of MobiFlight's page format.</summary>
        public const int Columns = 24;

        /// <summary>The colour letters MobiFlight's page format knows.</summary>
        public const string ColourLetters = "wgmeacryok";

        /// <summary>The sizes MobiFlight's page format knows: large and small.</summary>
        public const string SizeNumbers = "01";

        private const char DefaultColour = 'w';
        private static readonly CpFlightCduCell EmptyCell = new(' ', DefaultColour, 0);

        private readonly CpFlightCduCell[] cells;

        private CpFlightCduPage(CpFlightCduCell[] cells) => this.cells = cells;

        /// <summary>A page without any text.</summary>
        public static CpFlightCduPage Blank { get; } = new(CreateEmptyCells());

        /// <summary>The cells of a row, counted from 1.</summary>
        public ReadOnlySpan<CpFlightCduCell> Row(int row) => cells.AsSpan((row - 1) * Columns, Columns);

        /// <summary>
        /// Reads a page. Cells that are missing stay empty and cells beyond the page are ignored, because a page with a small
        /// mistake is more useful than none.
        /// </summary>
        /// <param name="error">Why the text is not a page; empty when it is one.</param>
        /// <returns>False when the text is not JSON or has no usable Data.</returns>
        public static bool TryParse(string json, out CpFlightCduPage page, out string error)
        {
            page = null;
            error = string.Empty;

            try
            {
                if (JObject.Parse(json ?? string.Empty)["Data"] is not JArray data)
                {
                    error = "The page has no Data list.";
                    return false;
                }

                var cells = CreateEmptyCells();
                for (var index = 0; index < Math.Min(data.Count, cells.Length); index++)
                {
                    cells[index] = ReadCell(data[index]);
                }

                page = new CpFlightCduPage(cells);
                return true;
            }
            catch (Exception ex)
            {
                // The text comes from a script outside this program, so anything can be wrong with it.
                error = $"The page cannot be read ({ex.GetType().Name}: {ex.Message}).";
                return false;
            }
        }

        // A cell is [] or ["A"], ["A","w"] or ["A","w",0]. A fourth entry (inverted) has no counterpart on this CDU.
        private static CpFlightCduCell ReadCell(JToken token)
        {
            if (token is not JArray { Count: > 0 } entries) return EmptyCell;

            var text = entries[0].Value<string>();
            if (string.IsNullOrEmpty(text)) return EmptyCell;

            var colour = entries.Count > 1 ? entries[1].Value<string>() : null;
            var size = entries.Count > 2 && entries[2].Value<int>() != 0 ? 1 : 0;
            return new CpFlightCduCell(text[0], string.IsNullOrEmpty(colour) ? DefaultColour : colour[0], size);
        }

        private static CpFlightCduCell[] CreateEmptyCells()
        {
            var cells = new CpFlightCduCell[Rows * Columns];
            Array.Fill(cells, EmptyCell);
            return cells;
        }
    }
}
