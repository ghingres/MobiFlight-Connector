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
        Knob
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

        public CpFlightChecklistStep(CpFlightChecklistStepKind kind, string label, string displayId = "",
            IEnumerable<string> beforeTest = null, string startValue = "")
        {
            Kind = kind;
            Label = label ?? string.Empty;
            DisplayId = displayId ?? string.Empty;
            BeforeTest = (beforeTest ?? []).ToList();
            StartValue = startValue ?? string.Empty;
        }
    }

    /// <summary>
    /// Builds the guided checklist of a capture from a device file: one step for every button, every two-position
    /// switch and every numeric window (whose knob is turned). The owner works through the steps one by one, and each
    /// step that is done or skipped is written to the capture file as a note, so the traffic before the note belongs to
    /// that control. A model without a device file has no checklist; its owner uses the free note box instead.
    /// </summary>
    public static class CpFlightCaptureChecklist
    {
        private const string SwitchOnSuffix = " ON";

        /// <summary>
        /// The steps for a model, in this order: buttons by key id, then switches by key id, then windows by index.
        /// Never throws; a null description gives an empty list.
        /// </summary>
        /// <param name="device">The model's device description, or null when the model has none.</param>
        public static IReadOnlyList<CpFlightChecklistStep> Build(CpFlightDeviceDescription device)
        {
            if (device is null) return [];

            var buttons = device.Keys
                .Where(key => key.Kind == CpFlightKeyKind.Momentary)
                .OrderBy(key => key.KeyId)
                .Select(key => new CpFlightChecklistStep(CpFlightChecklistStepKind.Button, key.Label));

            // A switch has two keys, "on" and "off": the owner flips one switch, so one step covers both.
            var switches = device.Keys
                .Where(key => key.Kind == CpFlightKeyKind.SwitchOn)
                .OrderBy(key => key.KeyId)
                .Select(key => new CpFlightChecklistStep(CpFlightChecklistStepKind.Switch, SwitchName(key.Label)));

            var knobs = device.Displays
                .OrderBy(display => display.DisplayIndex)
                .Select(display => new CpFlightChecklistStep(CpFlightChecklistStepKind.Knob, display.Label, display.DisplayId,
                    display.BeforeTest.Select(requirement => requirement.OutputId), display.StartValue));

            return buttons.Concat(switches).Concat(knobs).ToList();
        }

        /// <summary>The name of a switch from the label of its "on" key: "FD F/O ON" becomes "FD F/O".</summary>
        private static string SwitchName(string onLabel)
        {
            var label = (onLabel ?? string.Empty).Trim();
            return label.EndsWith(SwitchOnSuffix, StringComparison.OrdinalIgnoreCase) && label.Length > SwitchOnSuffix.Length
                ? label[..^SwitchOnSuffix.Length].TrimEnd()
                : label;
        }
    }
}
