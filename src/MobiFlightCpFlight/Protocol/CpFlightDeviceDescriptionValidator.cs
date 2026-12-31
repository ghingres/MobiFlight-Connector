using System.Collections.Generic;
using System.Linq;
using MobiFlightCpFlight.Values;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Checks the rules that the JSON schema cannot express because they span several entries.
    /// The schema already guarantees the shape of every single entry (required fields, number ranges, allowed kinds).
    /// </summary>
    public static class CpFlightDeviceDescriptionValidator
    {
        /// <summary>The text MobiFlight puts between the name and the serial of a controller (SerialNumber.SerialSeparator).</summary>
        private const string NameSeparator = "/ ";

        /// <summary>A selector with fewer positions than this cannot be turned.</summary>
        private const int MinSelectorPositions = 2;

        /// <summary>
        /// Returns one readable sentence per problem found; an empty list means the description is usable.
        /// Used on the raw entries (before a <see cref="CpFlightDeviceDescription"/> exists) so that duplicate ids
        /// are reported instead of throwing.
        /// </summary>
        /// <param name="values">The named values of the file; null means the file has none.</param>
        /// <param name="encoders">The knobs and selectors of the file; null means the file has none.</param>
        public static List<string> Validate(IReadOnlyList<CpFlightKeyInfo> keys,
            IReadOnlyList<CpFlightOutputInfo> outputs, IReadOnlyList<CpFlightDisplayInfo> displays,
            IReadOnlyList<CpFlightValueInfo> values = null, IReadOnlyList<CpFlightEncoderInfo> encoders = null)
        {
            List<string> problems = [];

            ReportDuplicates(problems, keys.Select(key => key.Command).Concat(keys.Select(key => key.ReleaseCommand).Where(command => command is not null)), "key command");
            ReportDuplicates(problems, outputs.Select(output => output.Id), "output id");
            // Once per output: an output may use one command for two of its own states.
            ReportDuplicates(problems, outputs.SelectMany(output => output.States.Values.Distinct()), "output command");
            ReportDuplicates(problems, displays.Select(display => display.Command), "display command");
            ReportDuplicates(problems, displays.Select(display => display.DisplayId), "display id");

            encoders ??= [];
            // The buttons of an encoder are numbered together with those of the keys.
            var buttons = keys.Select(key => key.Button).Concat(encoders.SelectMany(encoder => new[] { encoder.DecreaseButton, encoder.IncreaseButton, encoder.OnButton }));
            ReportDuplicates(problems, buttons.Where(button => button is not null).Select(button => button.Value), "button number");
            values ??= [];
            // Both are found by the start of a message, so they share their commands.
            ReportDuplicates(problems, encoders.Select(encoder => encoder.Command)
                .Concat(values.SelectMany(value => value.Parts).Where(part => !part.IsOffset).Select(part => part.Command)), "encoder command");
            ReportDuplicates(problems, encoders.Select(encoder => encoder.AxisId).Concat(values.Select(value => value.AxisId)), "axis id");

            ValidateEncoders(problems, encoders, displays);

            ValidateKeys(problems, keys);

            // An output id and a display id end up in the same MobiFlight definition, so they must not clash.
            var outputsById = outputs.GroupBy(output => output.Id).ToDictionary(group => group.Key, group => group.First());
            foreach (var display in displays.Where(display => outputsById.ContainsKey(display.DisplayId)))
            {
                problems.Add($"Display id '{display.DisplayId}' is also used by an output; ids must be unique across outputs and displays.");
            }

            foreach (var display in displays)
            {
                ValidateDisplayFormat(problems, display);
                ValidateDisplayTest(problems, display, outputsById);
            }

            ValidateRewrittenDisplays(problems, outputs, displays);

            ValidatePanelPower(problems, outputs);

            ValidateValues(problems, values);

            // A writable value is a display in the MobiFlight definition, so its id must not clash either.
            var displayIds = displays.Select(display => display.DisplayId).ToHashSet();
            foreach (var value in values.Where(value => value.Writable && (outputsById.ContainsKey(value.Id) || displayIds.Contains(value.Id))))
            {
                problems.Add($"Value id '{value.Id}' is also used by an output or a display; the id of a Writable value must be unique across all three.");
            }

            return problems;
        }

        /// <summary>
        /// Checks what the generated MobiFlight joystick definition needs, for a file with a Joystick block: the instance
        /// name the program looks for, and no more outputs than the definition can number. Returns one readable sentence
        /// per problem.
        /// </summary>
        /// <param name="model">The model name of the file.</param>
        /// <param name="joystick">The Joystick block, or null when the file has none.</param>
        /// <param name="isModule">
        /// True for the file of a chained module. One file can serve several modules, so their names may add something
        /// after the model ("CPFlight EFIS737 CAPT").
        /// </param>
        public static List<string> ValidateJoystick(string model, CpFlightJoystickInfo joystick,
            IReadOnlyList<CpFlightOutputInfo> outputs, IReadOnlyList<CpFlightDisplayInfo> displays, bool isModule = false,
            IReadOnlyList<CpFlightValueInfo> values = null)
        {
            List<string> problems = [];
            if (joystick is null) return problems;

            var expectedName = CpFlightJoystickInfo.InstanceNameFor(model);
            var hasModuleName = isModule && joystick.InstanceName.StartsWith(expectedName + " ", System.StringComparison.Ordinal);
            if (joystick.InstanceName != expectedName && !hasModuleName)
            {
                var allowed = isModule ? $"'{expectedName}', which a space and more text may follow" : $"'{expectedName}'";
                problems.Add($"The Joystick block has the InstanceName '{joystick.InstanceName}', but it must be {allowed}.");
            }

            // MobiFlight writes a controller as "name/ serial" and splits that text at the separator.
            if (joystick.InstanceName.Contains(NameSeparator))
            {
                problems.Add($"The InstanceName '{joystick.InstanceName}' contains '{NameSeparator}', which MobiFlight uses to separate a name from a serial.");
            }

            // The definition gives every output and window its own number, which has to fit in a byte.
            var numbered = outputs.Count + displays.Count + (values?.Count(value => value.Writable) ?? 0);
            if (numbered > byte.MaxValue)
            {
                problems.Add($"The file has {numbered} outputs and displays together, but a joystick definition can hold {byte.MaxValue}.");
            }

            return problems;
        }

        // A relative encoder reports a direction, which needs a button each way, and it does not know the value, so it cannot
        // be the knob of a window. An absolute encoder has no direction to press a button for.
        // "V" and two digits, for example V03.
        private const int ValueCommandLength = 3;

        private static void ValidateEncoders(List<string> problems, IReadOnlyList<CpFlightEncoderInfo> encoders, IReadOnlyList<CpFlightDisplayInfo> displays)
        {
            foreach (var encoder in encoders)
            {
                // The protocol only knows V messages as values; the session finds the others by the Position knobs.
                var isValueCommand = encoder.Command.StartsWith('V') && encoder.Command.Length == ValueCommandLength;
                if (isValueCommand == (encoder.Kind == CpFlightEncoderKind.Position))
                {
                    problems.Add($"Encoder {encoder.Command} ('{encoder.Label}') is {encoder.Kind}. A V command is Absolute or Relative, and every other command is a Position.");
                }

                var canBeSwitchedOff = encoder.OffAbove is not null && encoder.OnButton is not null;
                var hasOneOfBoth = encoder.OffAbove is not null || encoder.OnButton is not null;
                if (hasOneOfBoth && (!canBeSwitchedOff || encoder.Kind != CpFlightEncoderKind.Position))
                {
                    problems.Add($"Encoder {encoder.Command} ('{encoder.Label}'): OffAbove and OnButton belong together, and only a Position knob can have them.");
                }

                if (encoder.Kind != CpFlightEncoderKind.Relative)
                {
                    if (encoder.DecreaseButton is not null || encoder.IncreaseButton is not null)
                    {
                        problems.Add($"Encoder {encoder.Command} ('{encoder.Label}') is {encoder.Kind}, so it cannot have a DecreaseButton or an IncreaseButton.");
                    }

                    continue;
                }

                if (encoder.DecreaseButton is null || encoder.IncreaseButton is null)
                {
                    problems.Add($"Encoder {encoder.Command} ('{encoder.Label}') is Relative, so it needs a DecreaseButton and an IncreaseButton.");
                }

                if (displays.Any(display => display.Command == encoder.Command))
                {
                    problems.Add($"Encoder {encoder.Command} ('{encoder.Label}') is Relative, so no display can have the same Command.");
                }
            }
        }

        // A momentary key is a button of its own. A switch is two keys with one group label: the "on" key gives the button,
        // the "off" key is its release, so a button number there would never be used.
        private static void ValidateKeys(List<string> problems, IReadOnlyList<CpFlightKeyInfo> keys)
        {
            foreach (var key in keys)
            {
                var isMomentary = key.Kind == CpFlightKeyKind.Momentary;

                if (key.Kind == CpFlightKeyKind.SwitchOff && key.Button is not null)
                {
                    problems.Add($"Key {key.Command} ('{key.Label}') is a SwitchOff key, so it cannot have a Button; the switch uses the Button of its SwitchOn key.");
                }

                if (key.Kind != CpFlightKeyKind.SwitchOff && key.Button is null)
                {
                    problems.Add($"Key {key.Command} ('{key.Label}') is a {key.Kind} key, so it needs a Button number.");
                }

                if (!isMomentary && key.ReleaseCommand is not null)
                {
                    problems.Add($"Key {key.Command} ('{key.Label}') is a {key.Kind} key, so it cannot have a ReleaseCommand; only a Momentary key has one.");
                }

                if (isMomentary && key.GroupLabel is not null)
                {
                    problems.Add($"Key {key.Command} ('{key.Label}') is a Momentary key, so it cannot have a GroupLabel; only the positions of a switch or selector have one.");
                }

                if (!isMomentary && key.GroupLabel is null)
                {
                    problems.Add($"Key {key.Command} ('{key.Label}') is a {key.Kind} key, so it needs the GroupLabel of its switch or selector.");
                }
            }

            var selectors = keys.Where(key => key.Kind == CpFlightKeyKind.Position && key.GroupLabel is not null)
                .GroupBy(key => key.GroupLabel).ToDictionary(group => group.Key, group => group.Count());
            foreach (var (selector, _) in selectors.Where(entry => entry.Value < MinSelectorPositions))
            {
                problems.Add($"The selector with the GroupLabel '{selector}' has only one Position key, but it needs at least {MinSelectorPositions}.");
            }

            var switches = keys.Where(key => key.Kind is CpFlightKeyKind.SwitchOn or CpFlightKeyKind.SwitchOff && key.GroupLabel is not null)
                .GroupBy(key => key.GroupLabel).ToList();
            foreach (var shared in switches.Where(group => selectors.ContainsKey(group.Key)))
            {
                problems.Add($"The GroupLabel '{shared.Key}' is used by a switch and by a selector; each needs its own.");
            }

            foreach (var positions in switches)
            {
                var onCount = positions.Count(key => key.Kind == CpFlightKeyKind.SwitchOn);
                var offCount = positions.Count(key => key.Kind == CpFlightKeyKind.SwitchOff);
                if (onCount == 1 && offCount == 1) continue;

                problems.Add($"The switch with the GroupLabel '{positions.Key}' has {onCount} SwitchOn and {offCount} SwitchOff key(s), but it needs exactly one of each.");
            }
        }

        // The session waits for the switch positions the panel reports after the "on" command of its power output, so that
        // output needs an on and an off command. Without the state after the start, "on" would be sent to a panel that is
        // on already.
        private static void ValidatePanelPower(List<string> problems, IReadOnlyList<CpFlightOutputInfo> outputs)
        {
            var powerOutputs = outputs.Where(output => output.PanelPower).ToList();
            if (powerOutputs.Count > 1)
            {
                problems.Add($"{powerOutputs.Count} outputs have PanelPower ({string.Join(", ", powerOutputs.Select(output => $"'{output.Id}'"))}), but a panel has one.");
            }

            foreach (var output in powerOutputs)
            {
                if (output.StateAfterStart is null)
                {
                    problems.Add($"Output '{output.Id}' has PanelPower, so it needs StateAfterStart: the state the panel has when a session starts.");
                }

                if (!output.States.ContainsKey(CpFlightOutputInfo.OffState) || !output.States.ContainsKey(CpFlightOutputInfo.OnState))
                {
                    problems.Add($"Output '{output.Id}' has PanelPower, so its States need a command for 0 (off) and for 1 (on).");
                }
            }
        }

        // RewritesDisplay must name a display of the file.
        private static void ValidateRewrittenDisplays(List<string> problems, IReadOnlyList<CpFlightOutputInfo> outputs,
            IReadOnlyList<CpFlightDisplayInfo> displays)
        {
            foreach (var output in outputs.Where(output => output.RewritesDisplay is not null))
            {
                if (!displays.Any(display => display.DisplayId == output.RewritesDisplay))
                {
                    problems.Add($"Output '{output.Id}' has the display '{output.RewritesDisplay}' in RewritesDisplay, which the file does not declare.");
                }
            }
        }

        // The limits of a window must be in order and fit its digits, so a wrong file never makes the panel show nonsense.
        private static void ValidateDisplayFormat(List<string> problems, CpFlightDisplayInfo display)
        {
            var format = display.Format;
            if (format is null || format.Kind == CpFlightDisplayFormatKind.Degrees) return;

            if (format.Kind == CpFlightDisplayFormatKind.Text)
            {
                if (!format.HasUsablePattern)
                {
                    problems.Add($"Display '{display.DisplayId}' has a Format whose Pattern '{format.Pattern}' is not a regular expression.");
                }

                return;
            }

            if (format.Min >= format.Max)
            {
                problems.Add($"Display '{display.DisplayId}' has a Format whose Min ({format.Min}) is not below its Max ({format.Max}).");
            }

            if (format.Kind == CpFlightDisplayFormatKind.SpeedOrMach)
            {
                if (format.MachMin >= format.MachMax)
                {
                    problems.Add($"Display '{display.DisplayId}' has a Format whose MachMin is not below its MachMax.");
                }

                return;
            }

            if (format.Kind == CpFlightDisplayFormatKind.Number && format.Min < 0)
            {
                problems.Add($"Display '{display.DisplayId}' has a Format of Kind Number with a Min below 0; use SignedNumber.");
            }

            var longest = System.Math.Max(System.Math.Abs((long)format.Min), System.Math.Abs((long)format.Max)).ToString().Length;
            if (longest > format.Digits)
            {
                problems.Add($"Display '{display.DisplayId}' has a Format whose limits need {longest} digits, but Digits is {format.Digits}.");
            }
        }

        // The test fields of a display: every output a list names must exist and have the state, and every value must be one the window can
        // show, so a mistake in the file is reported when it loads and not while a panel is being tested.
        private static void ValidateDisplayTest(List<string> problems, CpFlightDisplayInfo display, Dictionary<string, CpFlightOutputInfo> outputsById)
        {
            var listed = display.BeforeTest.Select(requirement => ("BeforeTest", requirement))
                .Concat(display.AfterTest.Select(requirement => ("AfterTest", requirement)));
            foreach (var (listName, requirement) in listed)
            {
                if (!outputsById.TryGetValue(requirement.OutputId, out var output))
                {
                    problems.Add($"Display '{display.DisplayId}' lists output '{requirement.OutputId}' in {listName}, which the file does not declare.");
                }
                else if (!output.States.ContainsKey(requirement.State))
                {
                    problems.Add($"Display '{display.DisplayId}' lists output '{requirement.OutputId}' with state {requirement.State} in {listName}, but that output has no such state.");
                }
            }

            var values = display.TestValues.ToList();
            if (!string.IsNullOrEmpty(display.StartValue)) values.Add(display.StartValue);

            foreach (var value in values)
            {
                if (!CpFlightMcp737DisplayFormatter.TryFormat(display, value, out _))
                {
                    problems.Add($"Display '{display.DisplayId}' has the value '{value}' in TestValues or StartValue, which the window cannot show.");
                }
            }
        }

        // Rules for the "Values" section: unique ids, the commands its kind needs, limits for a value that is written, and no
        // two offsets that overlap (a 4 byte value at 0350 also covers 0351 to 0353).
        private static void ValidateValues(List<string> problems, IReadOnlyList<CpFlightValueInfo> values)
        {
            ReportDuplicates(problems, values.Select(entry => entry.Id), "value id");

            foreach (var value in values)
            {
                var commandCount = CpFlightValueFormatter.CommandCountOf(value.Kind);
                if (value.Parts.Count != commandCount)
                {
                    problems.Add($"Value '{value.Id}' has {value.Parts.Count} Commands, but a {value.Kind} has {commandCount}.");
                }

                var isPlainNumber = value.Kind == CpFlightValueKind.PlainNumber;
                if (value.Parts.Any(part => part.IsOffset == isPlainNumber))
                {
                    problems.Add($"Value '{value.Id}' is a {value.Kind}. The command of a PlainNumber is a text such as HF1A, and every other value has offset commands such as E003502.");
                }

                if (value.Writable && isPlainNumber)
                {
                    problems.Add($"Value '{value.Id}' is a PlainNumber, which the panel only sends, so it cannot be Writable.");
                }

                if (value.Writable && value.Min >= value.Max)
                {
                    problems.Add($"Value '{value.Id}' is Writable, so it needs a Min below its Max.");
                }

                foreach (var testValue in value.TestValues.Where(testValue => !CanBeSet(value, testValue)))
                {
                    problems.Add($"Value '{value.Id}' has '{testValue}' in TestValues, which cannot be set on the panel.");
                }
            }

            var owners = values.SelectMany(entry => entry.Parts.Where(entryPart => entryPart.IsOffset).Select(entryPart => (Value: entry, Part: entryPart))).ToList();

            for (var first = 0; first < owners.Count; first++)
            {
                for (var second = first + 1; second < owners.Count; second++)
                {
                    var a = owners[first];
                    var b = owners[second];
                    var overlap = a.Part.Offset < b.Part.Offset + b.Part.Size && b.Part.Offset < a.Part.Offset + a.Part.Size;
                    if (overlap)
                    {
                        problems.Add($"Value '{a.Value.Id}' (offset {a.Part.Offset:X4}, {a.Part.Size} byte(s)) overlaps value '{b.Value.Id}' (offset {b.Part.Offset:X4}, {b.Part.Size} byte(s)).");
                    }
                }
            }
        }

        // True when the owner can dial the text on the panel: a number that fits the kind of the value, and its limits when it has them.
        private static bool CanBeSet(CpFlightValueInfo value, string text)
        {
            if (value.Writable) return CpFlightValueFormatter.TryEncode(value, text, out _, out _);
            if (!CpFlightMcp737DisplayFormatter.TryParseNumber(text, out double number) || number < 0) return false;

            return value.Kind == CpFlightValueKind.PlainNumber || CpFlightValueFormatter.TryToRawValues(value.Kind, number, out _);
        }

        private static void ReportDuplicates<T>(List<string> problems, IEnumerable<T> values, string what)
        {
            foreach (var duplicate in values.GroupBy(value => value).Where(group => group.Count() > 1))
            {
                problems.Add($"Duplicate {what} {duplicate.Key}: it is used {duplicate.Count()} times, but must be unique.");
            }
        }
    }
}
