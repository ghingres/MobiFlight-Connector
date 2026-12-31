using System.Collections.Generic;

namespace MobiFlight.BrowserMessages.Outgoing
{
    /// <summary>The capture of one running CPFlight panel, as the dialog shows it.</summary>
    internal class CpFlightCaptureStatus
    {
        /// <summary>The model of the panel, as stored in its endpoint.</summary>
        public string Model { get; set; }

        /// <summary>The name of the panel, as stored in its endpoint.</summary>
        public string Name { get; set; }

        /// <summary>True while the capture file is open and being written. False when the capture stopped (size limit, disk error).</summary>
        public bool IsActive { get; set; }

        /// <summary>The name of the capture file, without its folder (the folder can contain the user's name).</summary>
        public string FileName { get; set; } = string.Empty;

        /// <summary>The modules connected to the panel, which have a guided checklist of their own.</summary>
        public List<CpFlightCaptureModuleInfo> Modules { get; set; } = [];
    }

    /// <summary>A module chained to a capturing panel.</summary>
    internal class CpFlightCaptureModuleInfo
    {
        /// <summary>The id of the module, for example "EFI1". Sent back to ask for its checklist and to test its outputs.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>The name the module has in MobiFlight, for example "CPFlight EFIS737 CAPT".</summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    /// Tells the dialog which CPFlight panels are capturing right now. Panels that do not capture, are disabled or are
    /// not running do not appear in the list. Sent when the dialog asks for the settings and after a note was added.
    /// </summary>
    internal class CpFlightCaptureUpdate
    {
        public List<CpFlightCaptureStatus> Captures { get; set; } = [];
    }
}
