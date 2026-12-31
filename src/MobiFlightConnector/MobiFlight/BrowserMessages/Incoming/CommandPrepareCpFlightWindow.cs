namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Prepares or clears one display window of a CPFlight panel for a capture step: preparing sets the outputs of the
    /// window's BeforeTest list and writes its StartValue (so the V/S window is on and shows a value to turn); clearing
    /// sets the outputs of its AfterTest list. Sent by the capture checklist when a knob step starts and when it ends.
    /// Refused while a config is running. The answer is a <c>CpFlightOutputTestResult</c> message.
    /// </summary>
    public class CommandPrepareCpFlightWindow
    {
        /// <summary>The model of the panel, as stored in its endpoint.</summary>
        public string Model { get; set; }

        /// <summary>The name of the panel, as stored in its endpoint.</summary>
        public string Name { get; set; }

        /// <summary>The id of the module chained to the panel, for example "EFI1"; null or empty for the panel itself.</summary>
        public string ModuleId { get; set; }

        /// <summary>The id of the display in the device file, for example "LCD VERTICAL SPEED".</summary>
        public string DisplayId { get; set; }

        /// <summary>True to prepare the window (BeforeTest and StartValue), false to clear it (AfterTest).</summary>
        public bool Prepare { get; set; }
    }
}
