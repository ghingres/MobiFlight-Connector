using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Schema;
using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Values;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>Raised when a device description file cannot be used; <see cref="Problems"/> lists every reason.</summary>
    public sealed class CpFlightDeviceDescriptionException : Exception
    {
        /// <summary>One readable sentence per problem, in the order they were found.</summary>
        public IReadOnlyList<string> Problems { get; }

        public CpFlightDeviceDescriptionException(string sourceName, IReadOnlyList<string> problems)
            : base($"{sourceName}: " + string.Join(" ", problems))
        {
            Problems = problems;
        }
    }

    /// <summary>
    /// Reads <c>device.&lt;name&gt;.json</c> device description files, the same way MobiFlight reads its own
    /// <c>*.joystick.json</c> files: loose files in a folder next to the program, checked against a JSON schema.
    /// A file is checked in two steps. First the schema checks the shape of each entry. Then
    /// <see cref="CpFlightDeviceDescriptionValidator"/> checks the rules that span entries (unique ids, switch pairs).
    /// </summary>
    public static class CpFlightDeviceDescriptionLoader
    {
        /// <summary>File name pattern of the device description files.</summary>
        public const string FilePattern = "device.*.json";

        /// <summary>File name of the JSON schema that every description file is checked against.</summary>
        public const string SchemaFileName = "cpflight-device.schema.json";

        // The shapes below mirror the JSON file. They exist only to read it; callers get the public classes.
        private sealed class DeviceFile
        {
            public string Model { get; set; }
            public string Label { get; set; }
            [JsonProperty(ItemConverterType = typeof(StringEnumConverter))]
            public List<CpFlightEndpointType> Connections { get; set; }
            public JoystickEntry Joystick { get; set; }
            public TimingEntry Timing { get; set; } = new();
            public List<KeyEntry> Keys { get; set; } = [];
            public List<OutputEntry> Outputs { get; set; } = [];
            public List<EncoderEntry> Encoders { get; set; } = [];
            public List<DisplayEntry> Displays { get; set; } = [];
            public List<ValueEntry> Values { get; set; } = [];
            public List<SideEntry> Sides { get; set; } = [];
            public MessagesEntry Messages { get; set; }
            public ScreenEntry Screen { get; set; }
            public LampsEntry Lamps { get; set; }
        }

        private sealed class SideEntry
        {
            public string Id { get; set; }
            public string Label { get; set; }
            public string PageFeed { get; set; }
            public Dictionary<string, string> Placeholders { get; set; } = [];
        }

        private sealed class MessagesEntry
        {
            public string Start { get; set; }
            public string End { get; set; }
            public List<string> OnConnect { get; set; } = [];
            public string IgnoreReceived { get; set; } = string.Empty;
        }

        private sealed class AreaEntry
        {
            public string Name { get; set; }
            public int FirstRow { get; set; }
            public int LastRow { get; set; }
            public string Command { get; set; }
        }

        // One size, colour or character: how MobiFlight's page writes it and what the CDU is sent for it.
        private sealed class CodeEntry
        {
            public string MobiFlight { get; set; }
            public string Name { get; set; }
            public string Send { get; set; }
        }

        private sealed class ScreenEntry
        {
            public List<AreaEntry> Areas { get; set; } = [];
            public string RowStart { get; set; } = string.Empty;
            public string RowEnd { get; set; } = string.Empty;
            public List<CodeEntry> Sizes { get; set; } = [];
            public List<CodeEntry> Colours { get; set; } = [];
            public string UnknownColour { get; set; }
            public List<CodeEntry> Characters { get; set; } = [];
            public string UnknownCharacter { get; set; }
        }

        private sealed class LampEntry
        {
            public int Position { get; set; }
            public string Id { get; set; }
            public string Description { get; set; }
        }

        private sealed class LampsEntry
        {
            public string Command { get; set; }
            public string On { get; set; }
            public string Off { get; set; }
            public List<LampEntry> Positions { get; set; } = [];
        }

        private sealed class JoystickEntry
        {
            public string InstanceName { get; set; }
            public string VendorId { get; set; }
            public string ProductId { get; set; }
            [JsonConverter(typeof(StringEnumConverter))]
            public CpFlightJoystickMode Mode { get; set; } = CpFlightJoystickMode.Use;
        }

        private sealed class TimingEntry
        {
            public int KnobHoldMs { get; set; } = CpFlightTimingInfo.DefaultKnobHoldMs;
            public int LedVerifyMs { get; set; } = CpFlightTimingInfo.DefaultLedVerifyMs;
            public int CommandSettleMs { get; set; } = CpFlightTimingInfo.DefaultCommandSettleMs;
            public int SwitchResendMs { get; set; } = CpFlightTimingInfo.DefaultSwitchResendMs;
            public int WriteStallMs { get; set; } = CpFlightTimingInfo.DefaultWriteStallMs;
            public int CloseWaitMs { get; set; } = CpFlightTimingInfo.DefaultCloseWaitMs;
            public int ValueJoinMs { get; set; } = CpFlightTimingInfo.DefaultValueJoinMs;
        }

        private sealed class EncoderEntry
        {
            public string Command { get; set; }
            public string Label { get; set; }
            public int AxisId { get; set; }
            [JsonConverter(typeof(StringEnumConverter))]
            public CpFlightEncoderKind Kind { get; set; } = CpFlightEncoderKind.Absolute;
            public int? DecreaseButton { get; set; }
            public int? IncreaseButton { get; set; }
            public int? OffAbove { get; set; }
            public int? OnButton { get; set; }
            public string Description { get; set; }
        }

        private sealed class KeyEntry
        {
            public string Command { get; set; }
            public string ReleaseCommand { get; set; }
            public int? Button { get; set; }
            public string Label { get; set; }
            public string GroupLabel { get; set; }
            [JsonConverter(typeof(StringEnumConverter))]
            public CpFlightKeyKind Kind { get; set; }
            public string Description { get; set; }
        }

        private sealed class OutputEntry
        {
            public string Id { get; set; }
            public string Label { get; set; }
            // The schema only allows numbers as names, so every entry can be read as state number and command.
            public Dictionary<int, string> States { get; set; } = [];
            public bool VerifyAfterSend { get; set; } = true;
            public bool ClearAtStop { get; set; } = true;
            public string RewritesDisplay { get; set; }
            public int? StateAfterStart { get; set; }
            public bool SendFirst { get; set; }
            public bool PanelPower { get; set; }
            public string Description { get; set; }
        }

        private sealed class RequirementEntry
        {
            public string Output { get; set; }
            public int State { get; set; }
        }

        private sealed class FormatEntry
        {
            [JsonConverter(typeof(StringEnumConverter))]
            public CpFlightDisplayFormatKind Kind { get; set; }
            public int Min { get; set; }
            public int Max { get; set; }
            public int Digits { get; set; }
            public int Step { get; set; } = 1;
            public double MachMin { get; set; }
            public double MachMax { get; set; }
            public string Pattern { get; set; }
            public int Length { get; set; }
        }

        private sealed class DisplayEntry
        {
            public string Command { get; set; }
            public string Id { get; set; }
            public string Label { get; set; }
            public string Description { get; set; }
            public List<RequirementEntry> BeforeTest { get; set; } = [];
            public List<RequirementEntry> AfterTest { get; set; } = [];
            public List<string> TestValues { get; set; } = [];
            public string StartValue { get; set; }
            public FormatEntry Format { get; set; }
        }

        private sealed class ValueEntry
        {
            public string Id { get; set; }
            public string Label { get; set; }
            public List<string> Commands { get; set; } = [];
            [JsonConverter(typeof(StringEnumConverter))]
            public CpFlightValueKind Kind { get; set; }
            public int AxisId { get; set; }
            public bool Writable { get; set; }
            public double Min { get; set; }
            public double Max { get; set; }
            public List<string> TestValues { get; set; } = [];
            public string Description { get; set; }
        }

        /// <summary>Reads the schema file. Throws <see cref="CpFlightDeviceDescriptionException"/> when it is unreadable.</summary>
        public static JSchema LoadSchema(string schemaFile)
        {
            try
            {
                return JSchema.Parse(File.ReadAllText(schemaFile));
            }
            catch (Exception ex)
            {
                // Reading or parsing the schema can fail in several ways (missing file, bad JSON, bad schema keywords);
                // all of them mean the same thing to the caller: no description can be checked.
                throw new CpFlightDeviceDescriptionException(schemaFile, new[] { $"The schema file cannot be read: {ex.Message}" });
            }
        }

        /// <summary>
        /// Parses and validates one description file's text.
        /// Throws <see cref="CpFlightDeviceDescriptionException"/> listing every problem found.
        /// </summary>
        /// <param name="json">The text of the description file.</param>
        /// <param name="schema">The schema from <see cref="LoadSchema"/>.</param>
        /// <param name="sourceName">Shown in error messages, normally the file path.</param>
        /// <param name="module">
        /// The chained module the file is read for, whose placeholders are filled in first; null for the file of a model,
        /// which has none.
        /// </param>
        public static CpFlightDeviceDescription Parse(string json, JSchema schema, string sourceName, CpFlightModuleInfo module = null)
        {
            ArgumentNullException.ThrowIfNull(schema);

            return Build(ReadDocument(json, sourceName), schema, sourceName, module?.Placeholders, isModule: module is not null);
        }

        /// <summary>
        /// Parses and validates the description file of a model. A model that is used on one of several sides (the Sides of an
        /// Ethernet CDU) gives one description for each side, in the order of the file; any other model gives one.
        /// Throws <see cref="CpFlightDeviceDescriptionException"/> listing every problem found.
        /// </summary>
        /// <param name="json">The text of the description file.</param>
        /// <param name="schema">The schema from <see cref="LoadSchema"/>.</param>
        /// <param name="sourceName">Shown in error messages, normally the file path.</param>
        /// <param name="readFile">
        /// Returns the text of another file in the same folder, for <c>KeysFrom</c>. An IOException means that there is no such file.
        /// </param>
        public static List<CpFlightDeviceDescription> ParseModel(string json, JSchema schema, string sourceName, Func<string, string> readFile)
        {
            ArgumentNullException.ThrowIfNull(schema);
            ArgumentNullException.ThrowIfNull(readFile);

            var document = ReadDocument(json, sourceName);
            InsertSharedKeys(document, sourceName, readFile);

            // Read without a check: each side is checked as a whole below, and a broken list then fails the schema.
            var sides = (document[SidesProperty] as JArray)?.OfType<JObject>().ToList() ?? [];
            if (sides.Count == 0) return [Build(document, schema, sourceName, placeholders: null, isModule: false)];

            var ids = sides.Select(side => side.Value<string>(nameof(SideEntry.Id))).ToList();
            if (ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() < ids.Count)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, ["Two Sides have the same Id."]);
            }

            return sides.Select((side, index) =>
            {
                var placeholders = (side[nameof(SideEntry.Placeholders)] as JObject)?.Properties()
                    .ToDictionary(property => property.Name, property => property.Value.ToString());
                return Build((JObject)document.DeepClone(), schema, sourceName, placeholders, isModule: false, sideIndex: index);
            }).ToList();
        }

        private const string KeysProperty = nameof(DeviceFile.Keys);
        private const string KeysFromProperty = "KeysFrom";
        private const string SidesProperty = nameof(DeviceFile.Sides);

        private static JObject ReadDocument(string json, string sourceName)
        {
            try
            {
                return JObject.Parse(json);
            }
            catch (JsonReaderException ex)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, new[] { $"The file is not valid JSON: {ex.Message}" });
            }
        }

        // Puts the Keys of the file that KeysFrom names into the document. Two devices with the same keys then have one list.
        private static void InsertSharedKeys(JObject document, string sourceName, Func<string, string> readFile)
        {
            if (document[KeysFromProperty] is not JToken reference) return;

            var fileName = reference.Type == JTokenType.String ? (string)reference : string.Empty;
            // A plain file name only, so a device file cannot make the program read a file elsewhere.
            if (string.IsNullOrEmpty(fileName) || fileName != Path.GetFileName(fileName))
            {
                throw new CpFlightDeviceDescriptionException(sourceName, ["KeysFrom must be the name of a device file in the same folder."]);
            }

            if (document[KeysProperty] is not null)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, ["The file has both Keys and KeysFrom; use one of them."]);
            }

            string sharedJson;
            try
            {
                sharedJson = readFile(fileName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, [$"KeysFrom names {fileName}, which cannot be read: {ex.Message}"]);
            }

            if (ReadDocument(sharedJson, $"{sourceName}, KeysFrom {fileName}")[KeysProperty] is not JArray { Count: > 0 } sharedKeys)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, [$"KeysFrom names {fileName}, which has no Keys of its own."]);
            }

            document[KeysProperty] = sharedKeys.DeepClone();
        }

        /// <summary>Fills in, checks and converts a parsed file.</summary>
        /// <param name="placeholders">What the marks of the file stand for; null for none.</param>
        /// <param name="isModule">True for the file of a chained module.</param>
        /// <param name="sideIndex">Which of the Sides of the file the description is for; ignored for a file without Sides.</param>
        private static CpFlightDeviceDescription Build(JObject document, JSchema schema, string sourceName,
            IReadOnlyDictionary<string, string> placeholders, bool isModule, int sideIndex = 0)
        {
            // Filled in before any check, so the schema and the validator see the commands the panel really sends.
            var placeholderProblems = CpFlightPlaceholders.Fill(document, placeholders);
            if (placeholderProblems.Count > 0)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, placeholderProblems);
            }

            if (!document.IsValid(schema, out IList<string> schemaErrors))
            {
                throw new CpFlightDeviceDescriptionException(sourceName, schemaErrors.ToList());
            }

            var file = document.ToObject<DeviceFile>();

            var keys = file.Keys.Select(entry => new CpFlightKeyInfo(entry.Command, entry.Label, entry.Kind, entry.Button, entry.GroupLabel, entry.Description, entry.ReleaseCommand)).ToList();
            var outputs = file.Outputs.Select(entry => new CpFlightOutputInfo(entry.Id, entry.States, entry.VerifyAfterSend, entry.ClearAtStop,
                entry.Description, entry.Label, entry.RewritesDisplay, entry.StateAfterStart, entry.SendFirst, entry.PanelPower)).ToList();
            var displays = file.Displays.Select(entry => new CpFlightDisplayInfo(entry.Command, entry.Id, entry.Label, entry.Description,
                entry.BeforeTest.Select(requirement => new CpFlightOutputRequirement(requirement.Output, requirement.State)),
                entry.AfterTest.Select(requirement => new CpFlightOutputRequirement(requirement.Output, requirement.State)),
                entry.TestValues,
                entry.StartValue,
                new CpFlightDisplayFormat(entry.Format.Kind, entry.Format.Min, entry.Format.Max, entry.Format.Digits, entry.Format.Step,
                    entry.Format.MachMin, entry.Format.MachMax, entry.Format.Pattern, entry.Format.Length))).ToList();
            var encoders = file.Encoders.Select(entry => new CpFlightEncoderInfo(entry.Command, entry.Label, entry.AxisId, entry.Description,
                entry.Kind, entry.DecreaseButton, entry.IncreaseButton, entry.OffAbove, entry.OnButton)).ToList();
            var joystick = file.Joystick is null ? null : new CpFlightJoystickInfo(file.Joystick.InstanceName,
                ParseUsbId(file.Joystick.VendorId), ParseUsbId(file.Joystick.ProductId), file.Joystick.Mode);

            var timing = new CpFlightTimingInfo(file.Timing.KnobHoldMs, file.Timing.LedVerifyMs, file.Timing.CommandSettleMs,
                file.Timing.SwitchResendMs, file.Timing.WriteStallMs, file.Timing.CloseWaitMs, file.Timing.ValueJoinMs);

            List<string> problems = [];
            // The second file of a module can have knobs only, and the trim panel only has windows.
            var canDoWithoutKeys = isModule && (encoders.Count > 0 || displays.Count > 0);
            if (keys.Count == 0 && !canDoWithoutKeys) problems.Add("Keys is empty; only the file of a module that has Encoders or Displays can do without keys.");

            var values = file.Values.Select(entry => new CpFlightValueInfo(entry.Id, entry.Label, entry.Kind, entry.AxisId, entry.Commands,
                entry.Writable, entry.Min, entry.Max, entry.Description, entry.TestValues)).ToList();
            problems.AddRange(CpFlightDeviceDescriptionValidator.Validate(keys, outputs, displays, values, encoders));
            var cdu = ToCdu(file, sideIndex);
            if (cdu is not null) problems.AddRange(CpFlightCduValidator.Validate(cdu, keys, outputs));
            problems.AddRange(CpFlightDeviceDescriptionValidator.ValidateJoystick(file.Model, joystick, outputs, displays, isModule || cdu is not null, values));
            if (problems.Count > 0)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, problems);
            }

            return new CpFlightDeviceDescription(file.Model, file.Label, keys, outputs, displays, sourceName, file.Connections, values, encoders, joystick, timing, cdu);
        }

        // The schema guarantees that a file has all four blocks or none, and that a text for one character has one.
        private static CpFlightCduInfo ToCdu(DeviceFile file, int sideIndex)
        {
            if (file.Screen is null) return null;

            var side = file.Sides[sideIndex];
            var screen = new CpFlightCduScreenInfo
            {
                Areas = file.Screen.Areas.Select(area => new CpFlightCduArea(area.Name, area.FirstRow, area.LastRow, area.Command)).ToList(),
                RowStart = file.Screen.RowStart,
                RowEnd = file.Screen.RowEnd,
                Sizes = ToCodes(file.Screen.Sizes),
                Colours = ToCodes(file.Screen.Colours),
                UnknownColour = file.Screen.UnknownColour,
                // A duplicate must not throw here: the validator reports it, from CharacterNames.
                Characters = file.Screen.Characters.GroupBy(entry => entry.MobiFlight[0]).ToDictionary(group => group.Key, group => group.Last().Send[0]),
                CharacterNames = ToCodes(file.Screen.Characters),
                UnknownCharacter = file.Screen.UnknownCharacter[0]
            };

            return new CpFlightCduInfo(
                new CpFlightCduSide(side.Id, side.Label, side.PageFeed, side.Placeholders),
                new CpFlightCduMessages(file.Messages.Start, file.Messages.End, file.Messages.OnConnect, file.Messages.IgnoreReceived),
                screen,
                new CpFlightCduLampsInfo(file.Lamps.Command, file.Lamps.On, file.Lamps.Off,
                    file.Lamps.Positions.Select(lamp => new CpFlightCduLamp(lamp.Position, lamp.Id, lamp.Description ?? string.Empty))));
        }

        private static List<CpFlightCduCode> ToCodes(IEnumerable<CodeEntry> entries)
            => entries.Select(entry => new CpFlightCduCode(entry.MobiFlight, entry.Name, entry.Send)).ToList();

        // USB ids are written as in MobiFlight's own definitions ("0x0403"). The schema guarantees the form.
        private static int ParseUsbId(string idText)
            => int.Parse(idText.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

        /// <summary>
        /// Loads the description file of every model below <paramref name="folder"/>. The files of chained modules are left
        /// to <see cref="CpFlightModuleDeviceCatalog"/>, because one of them can describe several modules. A file that fails is skipped and its problems are
        /// added to <paramref name="problems"/>, so one broken file never hides the others. When two files describe the
        /// same model the first one found wins and the second is reported. A model with Sides gives one description for each.
        /// </summary>
        /// <param name="folder">The folder to search, including its sub-folders (MobiFlight uses "Joysticks").</param>
        /// <param name="problems">Receives one sentence per problem, each starting with the file path.</param>
        public static List<CpFlightDeviceDescription> LoadFolder(string folder, List<string> problems)
        {
            ArgumentNullException.ThrowIfNull(problems);

            List<CpFlightDeviceDescription> devices = [];
            if (!Directory.Exists(folder))
            {
                problems.Add($"The folder '{folder}' does not exist, so no CPFlight device descriptions were loaded.");
                return devices;
            }

            var schemaFile = Directory.GetFiles(folder, SchemaFileName, SearchOption.AllDirectories).FirstOrDefault();
            if (schemaFile is null)
            {
                problems.Add($"The schema file {SchemaFileName} was not found below '{folder}'.");
                return devices;
            }

            JSchema schema;
            try
            {
                schema = LoadSchema(schemaFile);
            }
            catch (CpFlightDeviceDescriptionException ex)
            {
                problems.AddRange(ex.Problems.Select(problem => $"{schemaFile}: {problem}"));
                return devices;
            }

            var moduleFiles = CpFlightFamilyCatalog.FindModuleDeviceFiles(folder);
            foreach (var descriptionFile in Directory.GetFiles(folder, FilePattern, SearchOption.AllDirectories).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                if (moduleFiles.Contains(Path.GetFileName(descriptionFile))) continue;

                try
                {
                    var folderOfFile = Path.GetDirectoryName(descriptionFile);
                    var sides = ParseModel(File.ReadAllText(descriptionFile), schema, descriptionFile, fileName => File.ReadAllText(Path.Combine(folderOfFile, fileName)));
                    var model = sides[0].Model;
                    var alreadyLoaded = devices.FirstOrDefault(known => known.Model == model);
                    if (alreadyLoaded is not null)
                    {
                        problems.Add($"{descriptionFile}: model {model} is already described by {alreadyLoaded.SourceName}; this file is ignored.");
                        continue;
                    }

                    devices.AddRange(sides);
                }
                catch (CpFlightDeviceDescriptionException ex)
                {
                    problems.AddRange(ex.Problems.Select(problem => $"{descriptionFile}: {problem}"));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    problems.Add($"{descriptionFile}: the file cannot be read: {ex.Message}");
                }
            }

            return devices;
        }
    }
}
