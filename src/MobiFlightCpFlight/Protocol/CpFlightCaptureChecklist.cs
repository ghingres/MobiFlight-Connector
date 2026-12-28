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
        /// <summary>
        /// The steps for a model, in this order: buttons by button number, then switches by button number, then windows by command.
        /// Never throws; a null description gives an empty list.
        /// </summary>
        /// <param name="device">The model's device description, or null when the model has none.</param>
        public static IReadOnlyList<CpFlightChecklistStep> Build(CpFlightDeviceDescription device)
        {
            if (device is null) return [];

            var buttons = device.Keys
                .Where(key => key.Kind == CpFlightKeyKind.Momentary)
                .OrderBy(key => key.Button)
                .Select(key => new CpFlightChecklistStep(CpFlightChecklistStepKind.Button, key.Label));

            // A switch has two keys, "on" and "off": the owner flips one switch, so one step covers both.
            var switches = device.SwitchGroups
                .OrderBy(group => group.Button)
                .Select(group => new CpFlightChecklistStep(CpFlightChecklistStepKind.Switch, group.Label));

            var knobs = device.Displays
                .OrderBy(display => display.Command, StringComparer.Ordinal)
                .Select(display => new CpFlightChecklistStep(CpFlightChecklistStepKind.Knob, display.Label, display.DisplayId,
                    display.BeforeTest.Select(requirement => requirement.OutputId), display.StartValue));

            return buttons.Concat(switches).Concat(knobs).ToList();
        }
    }
}
