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

            JObject document;
            try
            {
                document = JObject.Parse(json);
            }
            catch (JsonReaderException ex)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, new[] { $"The file is not valid JSON: {ex.Message}" });
            }

            // Filled in before any check, so the schema and the validator see the commands the panel really sends.
            var placeholderProblems = CpFlightPlaceholders.Fill(document, module?.Placeholders);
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
            var canDoWithoutKeys = module is not null && (encoders.Count > 0 || displays.Count > 0);
            if (keys.Count == 0 && !canDoWithoutKeys) problems.Add("Keys is empty; only the file of a module that has Encoders or Displays can do without keys.");

            var values = file.Values.Select(entry => new CpFlightValueInfo(entry.Id, entry.Label, entry.Kind, entry.AxisId, entry.Commands,
                entry.Writable, entry.Min, entry.Max, entry.Description)).ToList();
            problems.AddRange(CpFlightDeviceDescriptionValidator.Validate(keys, outputs, displays, values, encoders));
            problems.AddRange(CpFlightDeviceDescriptionValidator.ValidateJoystick(file.Model, joystick, outputs, displays, isModule: module is not null, values));
            if (problems.Count > 0)
            {
                throw new CpFlightDeviceDescriptionException(sourceName, problems);
            }

            return new CpFlightDeviceDescription(file.Model, file.Label, keys, outputs, displays, sourceName, file.Connections, values, encoders, joystick, timing);
        }


        // USB ids are written as in MobiFlight's own definitions ("0x0403"). The schema guarantees the form.
        private static int ParseUsbId(string idText)
            => int.Parse(idText.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

        /// <summary>
        /// Loads the description file of every model below <paramref name="folder"/>. The files of chained modules are left
        /// to <see cref="CpFlightModuleDeviceCatalog"/>, because one of them can describe several modules. A file that fails is skipped and its problems are
        /// added to <paramref name="problems"/>, so one broken file never hides the others. When two files describe the
        /// same model the first one found wins and the second is reported.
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
                    var device = Parse(File.ReadAllText(descriptionFile), schema, descriptionFile);
                    var alreadyLoaded = devices.FirstOrDefault(known => known.Model == device.Model);
                    if (alreadyLoaded is not null)
                    {
                        problems.Add($"{descriptionFile}: model {device.Model} is already described by {alreadyLoaded.SourceName}; this file is ignored.");
                        continue;
                    }

                    devices.Add(device);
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
