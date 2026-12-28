using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// Decides which outputs of a panel the guided output test may switch on, so an owner can check that the LEDs light
    /// as the device file says. Only outputs with <see cref="CpFlightOutputInfo.VerifyAfterSend"/> and an on and an off
    /// command qualify, which are the plain LEDs. The file turns VerifyAfterSend off for an output whose command must not
    /// be repeated (lamp test, which restarts when sent again, and the backlight) and for the outputs whose state changes
    /// how the panel behaves, not only what it shows (Mach mode, speed letter, auto-throttle disengage, battery and the
    /// display windows).
    /// </summary>
    public static class CpFlightOutputTest
    {
        /// <summary>The ids of the outputs the test may switch on, in the order of the device file. Never throws; null gives an empty list.</summary>
        /// <param name="device">The model's device description, or null when the model has none.</param>
        public static IReadOnlyList<string> Build(CpFlightDeviceDescription device)
        {
            if (device is null) return [];

            return device.Outputs.Where(IsTestable).Select(output => output.Id).ToList();
        }

        /// <summary>True when the output with this id exists in the description and the test may switch it.</summary>
        public static bool IsTestable(CpFlightDeviceDescription device, string outputId)
        {
            var output = device?.FindOutput(outputId);
            return output is not null && IsTestable(output);
        }

        private static bool IsTestable(CpFlightOutputInfo output)
            => output.VerifyAfterSend
                && output.States.ContainsKey(CpFlightOutputInfo.OffState) && output.States.ContainsKey(CpFlightOutputInfo.OnState);
    }
}
