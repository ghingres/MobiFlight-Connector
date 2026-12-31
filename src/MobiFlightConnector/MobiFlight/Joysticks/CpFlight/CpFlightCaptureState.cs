using System.Collections.Generic;
using System.Linq;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>A module chained to a panel that is being captured, so its traffic is in the same file.</summary>
    /// <param name="Id">The id of the module's controller, for example "EFI1" or "ASP1-2".</param>
    /// <param name="Name">The name the controller has in MobiFlight, for example "CPFlight EFIS737 CAPT".</param>
    public sealed record CpFlightCaptureModule(string Id, string Name);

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

        /// <summary>The modules connected to the panel, in the order of their ids. Empty for a panel without any.</summary>
        public IReadOnlyList<CpFlightCaptureModule> Modules { get; }

        public CpFlightCaptureState(string model, string name, bool isActive, string fileName, IEnumerable<CpFlightCaptureModule> modules = null)
        {
            Model = model;
            Name = name;
            IsActive = isActive;
            FileName = fileName ?? string.Empty;
            Modules = (modules ?? []).ToList();
        }
    }
}
