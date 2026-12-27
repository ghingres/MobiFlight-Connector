namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>What the joystick manager knows about the capture of one running CPFlight panel.</summary>
    public sealed class CpFlightCaptureState
    {
        /// <summary>The model of the panel, as stored in its endpoint.</summary>
        public string Model { get; }

        /// <summary>The name of the panel, as stored in its endpoint.</summary>
        public string Name { get; }

        /// <summary>True while the capture file is open and being written.</summary>
        public bool IsActive { get; }

        /// <summary>The name of the capture file without its folder.</summary>
        public string FileName { get; }

        public CpFlightCaptureState(string model, string name, bool isActive, string fileName)
        {
            Model = model;
            Name = name;
            IsActive = isActive;
            FileName = fileName ?? string.Empty;
        }
    }
}
