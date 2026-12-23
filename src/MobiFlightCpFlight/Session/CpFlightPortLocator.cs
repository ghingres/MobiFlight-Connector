using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;

namespace MobiFlightCpFlight.Session
{
    public readonly struct CpFlightPortInfo
    {
        public string PortName { get; }
        public int VendorId { get; }
        public int ProductId { get; }
        /// <summary>USB-serial chip serial number from the PnP device id, or empty. Used to re-find the port if Windows renumbers it.</summary>
        public string ChipSerial { get; }

        public CpFlightPortInfo(string portName, int vendorId, int productId, string chipSerial)
        {
            PortName = portName; VendorId = vendorId; ProductId = productId; ChipSerial = chipSerial ?? string.Empty;
        }
    }

    /// <summary>
    /// Lists serial ports with a given USB VID/PID (WMI Win32_PnPEntity, same approach as the Moza port locator).
    /// The MCP737EL uses a generic FTDI chip (VID 0403 / PID 6001, hardware id "FTDIBUS\COMPORT&amp;VID_0403&amp;PID_6001"),
    /// so a match only means "candidate": the user must choose which candidate is the panel.
    /// </summary>
    public static class CpFlightPortLocator
    {
        public const int FtdiVendorId = 0x0403;
        public const int FtdiDefaultProductId = 0x6001;

        private static readonly Regex HardwareIdPattern = new Regex(@"VID_(?<vid>[0-9A-Fa-f]{4})&PID_(?<pid>[0-9A-Fa-f]{4})");
        private static readonly Regex PortNamePattern = new Regex(@"\((?<port>COM\d+)\)");
        // FTDI instance ids look like FTDIBUS\VID_0403+PID_6001+<serial>\0000 (format assumed, not yet captured on the target PC)
        private static readonly Regex InstanceSerialPattern = new Regex(@"VID_[0-9A-Fa-f]{4}\+PID_[0-9A-Fa-f]{4}\+(?<sn>[0-9A-Za-z]+)\\");

        /// <summary>
        /// Finds the serial ports of USB devices with the given ids. A failing WMI query gives an empty list, so the
        /// dialog still opens, but the reason is passed to <paramref name="reportProblem"/> so it is not mistaken for
        /// "no panel connected".
        /// </summary>
        /// <param name="vendorId">USB vendor id.</param>
        /// <param name="productId">USB product id.</param>
        /// <param name="reportProblem">Receives the reason when the query failed. Optional.</param>
        public static IReadOnlyList<CpFlightPortInfo> FindCandidates(int vendorId = FtdiVendorId, int productId = FtdiDefaultProductId,
            Action<string> reportProblem = null)
        {
            List<CpFlightPortInfo> result = [];
            try
            {
                using (var searcher = new ManagementObjectSearcher("root\\CIMV2",
                    "SELECT * FROM Win32_PnPEntity WHERE ClassGuid=\"{4d36e978-e325-11ce-bfc1-08002be10318}\""))
                {
                    foreach (ManagementObject obj in searcher.Get().Cast<ManagementObject>())
                    {
                        string hardwareId = (obj["HardwareID"] as string[])?.FirstOrDefault() ?? "";
                        string caption = obj["Caption"] as string ?? "";
                        string pnpId = obj["PNPDeviceID"] as string ?? "";
                        if (TryParsePnpEntity(hardwareId, caption, pnpId, out var info)
                            && info.VendorId == vendorId && info.ProductId == productId)
                            result.Add(info);
                    }
                }
            }
            catch (Exception ex) when (ex is ManagementException || ex is System.Runtime.InteropServices.COMException
                                       || ex is UnauthorizedAccessException || ex is InvalidOperationException
                                       || ex is PlatformNotSupportedException)
            {
                // WMI is not available (service stopped, no rights, or not Windows): behave as if no port was found.
                reportProblem?.Invoke($"The list of USB serial ports could not be read ({ex.GetType().Name}: {ex.Message}).");
                return [];
            }
            return result;
        }

        internal static bool TryParsePnpEntity(string hardwareId, string caption, string pnpDeviceId, out CpFlightPortInfo info)
        {
            info = default;
            if (string.IsNullOrEmpty(hardwareId) || string.IsNullOrEmpty(caption)) return false;

            var idMatch = HardwareIdPattern.Match(hardwareId);
            if (!idMatch.Success) return false;
            var portMatch = PortNamePattern.Match(caption);
            if (!portMatch.Success) return false;

            string sn = string.Empty;
            if (!string.IsNullOrEmpty(pnpDeviceId))
            {
                var snMatch = InstanceSerialPattern.Match(pnpDeviceId);
                if (snMatch.Success) sn = snMatch.Groups["sn"].Value;
            }

            info = new CpFlightPortInfo(
                portMatch.Groups["port"].Value,
                Convert.ToInt32(idMatch.Groups["vid"].Value, 16),
                Convert.ToInt32(idMatch.Groups["pid"].Value, 16),
                sn);
            return true;
        }
    }
}
