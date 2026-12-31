namespace MobiFlight.BrowserMessages.Incoming
{
    /// <summary>
    /// Switches one LED of a CPFlight panel on or off for the guided output test, shows a test value in a window, or (with
    /// <see cref="LeaveAsIs"/>) switches an output a window names in its BeforeTest or AfterTest list. Refused while a config
    /// is running and for anything else. The answer is a <c>CpFlightOutputTestResult</c> message.
    /// </summary>
    public class CommandSetCpFlightTestOutput
    {
        /// <summary>The model of the panel, as stored in its endpoint.</summary>
        public string Model { get; set; }

        /// <summary>The name of the panel, as stored in its endpoint.</summary>
        public string Name { get; set; }

        /// <summary>The id of the module chained to the panel, for example "EFI1"; null or empty for the panel itself.</summary>
        public string ModuleId { get; set; }

        /// <summary>The id of the output in the device file, for example "N1"; for a display window the id of the display, for example "LCD HEADING".</summary>
        public string OutputId { get; set; }

        /// <summary>
        /// Set for a seven-segment window only: the test value to show in it, one of the values of the checklist. It must
        /// be one of the test values, otherwise the request is refused. <see cref="On"/> is ignored then.
        /// </summary>
        public string Value { get; set; }

        /// <summary>True to switch the LED on, false to switch it off.</summary>
        public bool On { get; set; }

        /// <summary>
        /// True for the "Windows for input tests" switches: the output (any output a window names in BeforeTest or
        /// AfterTest, including a LED such as V/S) is switched and stays as it is when the output test ends.
        /// </summary>
        public bool LeaveAsIs { get; set; }
    }
}
