using System.Collections.Generic;

namespace MobiFlight.BrowserMessages.Outgoing
{
    /// <summary>One step of the guided capture checklist.</summary>
    internal class CpFlightChecklistStepInfo
    {
        /// <summary>The name of a <c>CpFlightChecklistStepKind</c>, or "Led" for an output step. The dialog words the instruction from it.</summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>The name of the control, for example "HDG SEL".</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>For a knob step: the id of the window in the device file, sent back to prepare it. Empty otherwise.</summary>
        public string DisplayId { get; set; } = string.Empty;

        /// <summary>For a knob step: the ids of the outputs MobiFlight switches on when the step starts. Empty when the window needs none.</summary>
        public List<string> BeforeTest { get; set; } = [];

        /// <summary>For a knob step: the value MobiFlight writes to the window when the step starts, or empty.</summary>
        public string StartValue { get; set; } = string.Empty;

        /// <summary>For a selector step: the names of its positions, in the order of the device file. Empty otherwise.</summary>
        public List<string> Positions { get; set; } = [];

        /// <summary>For a value step: the value to set, for example "110.30". Empty when any value will do.</summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>How many clicks to turn, or how many seconds to hold; 0 when the kind has no number.</summary>
        public int Count { get; set; }
    }

    /// <summary>One value the guided output test shows in one seven-segment window.</summary>
    internal class CpFlightDisplayTestStepInfo
    {
        /// <summary>The id of the display in the device file, for example "LCD HEADING". Sent back to show the value.</summary>
        public string DisplayId { get; set; } = string.Empty;

        /// <summary>The label of the window, for example "HEADING".</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>The value shown, for example "188". Sent back unchanged to show it.</summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>
        /// The ids of the outputs the test sets first so the window can show the value, for example "V/S WINDOW".
        /// Empty when the window needs none.
        /// </summary>
        public List<string> Prerequisites { get; set; } = [];
    }

    /// <summary>
    /// The guided capture checklist of one panel model, built from its device file. The list is empty when the model has
    /// no device file, in which case the dialog offers only the free note box.
    /// </summary>
    internal class CpFlightChecklistUpdate
    {
        /// <summary>The model the steps belong to. For a module, the model of the panel it was asked for with.</summary>
        public string Model { get; set; } = string.Empty;

        /// <summary>The id of the module the steps belong to; empty for the panel itself.</summary>
        public string ModuleId { get; set; } = string.Empty;

        public List<CpFlightChecklistStepInfo> Steps { get; set; } = [];

        /// <summary>
        /// The outputs the guided output test may switch (plain LEDs of the device file), in file order. Each step has
        /// the kind "Led" and the output id as its label. Empty when the model has none.
        /// </summary>
        public List<CpFlightChecklistStepInfo> OutputSteps { get; set; } = [];

        /// <summary>
        /// The values the output test shows in the seven-segment windows, window by window in file order, two per
        /// window. Empty when the model has no windows the test knows.
        /// </summary>
        public List<CpFlightDisplayTestStepInfo> DisplaySteps { get; set; } = [];

        /// <summary>
        /// The outputs the capture card may switch on or off for an input capture: every output a window names in its
        /// BeforeTest or AfterTest list, each once. Empty when the model has none.
        /// </summary>
        public List<string> WindowOutputs { get; set; } = [];
    }
}
