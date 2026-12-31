using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>What kind of control a step of the capture checklist is about. The kind decides how the dialog words the instruction.</summary>
    public enum CpFlightChecklistStepKind
    {
        /// <summary>A momentary button: press and release it.</summary>
        Button,
        /// <summary>A two-position switch: flip it to the other position and back.</summary>
        Switch,
        /// <summary>A knob that drives a numeric window: turn it one click each way.</summary>
        Knob,
        /// <summary>A button that also reports when it is let go: hold it for a while.</summary>
        HoldButton,
        /// <summary>A selector with named positions: turn it to each of them.</summary>
        Selector,
        /// <summary>A knob without end stops that reports steps: turn it slowly, a few clicks each way.</summary>
        StepKnob,
        /// <summary>The same knob, turned fast each way, because the panel may then report bigger steps.</summary>
        StepKnobFast,
        /// <summary>A knob that reports a number and has no window (the bank angle selector): turn it to every position.</summary>
        NumberKnob,
        /// <summary>A knob with end stops: turn it from one end to the other and back.</summary>
        RangeKnob,
        /// <summary>A knob with end stops that can be switched off by pressing it: the same, then off and on.</summary>
        RangeKnobWithOff,
        /// <summary>A finished value, such as a radio frequency: set it on the panel and send it.</summary>
        Value
    }

    /// <summary>One thing the owner of a panel is asked to do while the traffic is being captured.</summary>
    public sealed class CpFlightChecklistStep
    {
        /// <summary>What kind of control the step is about.</summary>
        public CpFlightChecklistStepKind Kind { get; }

        /// <summary>The name of the control as the device file gives it, for example "HDG SEL".</summary>
        public string Label { get; }

        /// <summary>For a knob step: the id of the window in the device file. Empty for a button or a switch.</summary>
        public string DisplayId { get; }

        /// <summary>For a knob step: the ids of the outputs MobiFlight switches on before the step (the window's BeforeTest list).</summary>
        public IReadOnlyList<string> BeforeTest { get; }

        /// <summary>For a knob step: the value written to the window when the step starts (its StartValue), or empty.</summary>
        public string StartValue { get; }

        /// <summary>For a selector step: the names of its positions, in the order of the device file. Empty otherwise.</summary>
        public IReadOnlyList<string> Positions { get; }

        /// <summary>For a value step: the value to set, for example "110.30". Empty when any value will do.</summary>
        public string Value { get; }

        /// <summary>How many clicks to turn, or how many seconds to hold; 0 when the kind has no number.</summary>
        public int Count { get; }

        public CpFlightChecklistStep(CpFlightChecklistStepKind kind, string label, string displayId = "",
            IEnumerable<string> beforeTest = null, string startValue = "", IEnumerable<string> positions = null,
            string value = "", int count = 0)
        {
            Kind = kind;
            Label = label ?? string.Empty;
            DisplayId = displayId ?? string.Empty;
            BeforeTest = (beforeTest ?? []).ToList();
            StartValue = startValue ?? string.Empty;
            Positions = (positions ?? []).ToList();
            Value = value ?? string.Empty;
            Count = count;
        }
    }

    /// <summary>
    /// Builds the guided checklist of a capture from the device file of a panel or of a module chained to it, so that every
    /// control the file describes is used once: buttons, switches, selectors, knobs and finished values. The owner works through the steps one by one, and each
    /// step that is done or skipped is written to the capture file as a note, so the traffic before the note belongs to
    /// that control. A model without a device file has no checklist; its owner uses the free note box instead.
    /// </summary>
    public static class CpFlightCaptureChecklist
    {
        /// <summary>
        /// The steps for a model, in this order: buttons, switches and selectors, each by button number, then windows by command,
        /// then the other knobs and the finished values in the order of the file.
        /// Never throws; a null description gives an empty list.
        /// </summary>
        /// <param name="device">The model's device description, or null when the model has none.</param>
        /// <param name="options">The numbers the instructions use; null means the defaults.</param>
        public static IReadOnlyList<CpFlightChecklistStep> Build(CpFlightDeviceDescription device, CpFlightChecklistOptions options = null)
        {
            if (device is null) return [];

            options ??= new CpFlightChecklistOptions();

            var buttons = device.Keys
                .Where(key => key.Kind == CpFlightKeyKind.Momentary)
                .OrderBy(key => key.Button)
                .Select(key => key.ReleaseCommand is null
                    ? new CpFlightChecklistStep(CpFlightChecklistStepKind.Button, key.Label)
                    : new CpFlightChecklistStep(CpFlightChecklistStepKind.HoldButton, key.Label, count: options.HoldSeconds));

            // A switch has two keys, "on" and "off": the owner flips one switch, so one step covers both.
            var switches = device.SwitchGroups
                .OrderBy(group => group.Button)
                .Select(group => new CpFlightChecklistStep(CpFlightChecklistStepKind.Switch, group.Label));

            // The positions of one selector share a group label.
            var selectors = device.Keys
                .Where(key => key.Kind == CpFlightKeyKind.Position)
                .GroupBy(key => key.GroupLabel)
                .OrderBy(positions => positions.Min(key => key.Button))
                .Select(positions => new CpFlightChecklistStep(CpFlightChecklistStepKind.Selector, positions.Key,
                    positions: positions.OrderBy(key => key.Button).Select(key => key.Label)));

            // A window without a knob of its own (the trim display) only shows something, so there is nothing to turn.
            var windowKnobs = device.Displays
                .Where(display => device.FindEncoder(display.Command) is not null)
                .OrderBy(display => display.Command, StringComparer.Ordinal)
                .Select(display => new CpFlightChecklistStep(CpFlightChecklistStepKind.Knob, display.Label, display.DisplayId,
                    display.BeforeTest.Select(requirement => requirement.OutputId), display.StartValue));

            var otherKnobs = device.Encoders
                .Where(encoder => device.FindDisplay(encoder.Command) is null)
                .SelectMany(encoder => StepsOf(encoder, options));

            var values = device.Values.SelectMany(StepsOf);

            return [.. buttons, .. switches, .. selectors, .. windowKnobs, .. otherKnobs, .. values];
        }

        // Slow and fast turns are steps of their own, so the note in the capture tells which messages belong to which.
        private static IEnumerable<CpFlightChecklistStep> StepsOf(CpFlightEncoderInfo encoder, CpFlightChecklistOptions options)
            => encoder.Kind switch
            {
                CpFlightEncoderKind.Relative =>
                [
                    new CpFlightChecklistStep(CpFlightChecklistStepKind.StepKnob, encoder.Label, count: options.KnobClicks),
                    new CpFlightChecklistStep(CpFlightChecklistStepKind.StepKnobFast, encoder.Label),
                ],
                CpFlightEncoderKind.Position when encoder.OffAbove is not null =>
                    [new CpFlightChecklistStep(CpFlightChecklistStepKind.RangeKnobWithOff, encoder.Label)],
                CpFlightEncoderKind.Position => [new CpFlightChecklistStep(CpFlightChecklistStepKind.RangeKnob, encoder.Label)],
                _ => [new CpFlightChecklistStep(CpFlightChecklistStepKind.NumberKnob, encoder.Label)],
            };

        // One step for each test value; one step without a value when the file gives none.
        private static IEnumerable<CpFlightChecklistStep> StepsOf(CpFlightValueInfo value)
            => value.TestValues.DefaultIfEmpty(string.Empty)
                .Select(testValue => new CpFlightChecklistStep(CpFlightChecklistStepKind.Value, value.Label, value: testValue));
    }
}
