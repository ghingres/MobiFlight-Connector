using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// What <c>cpflight.config.json</c> says: the device families with their models, and the modules a panel chain can
    /// report in its <c>MOD485</c> message. See <see cref="CpFlightFamilyCatalog"/> for how it is read.
    /// </summary>
    public sealed class CpFlightConfig
    {
        /// <summary>A configuration with nothing in it, which is what an unreadable file gives.</summary>
        public static readonly CpFlightConfig Empty = new CpFlightConfig([], []);

        /// <summary>The device families, in file order.</summary>
        public IReadOnlyList<CpFlightFamilyInfo> Families { get; }

        /// <summary>The module ids of a panel chain, in file order.</summary>
        public IReadOnlyList<CpFlightModuleInfo> Modules { get; }

        public CpFlightConfig(IEnumerable<CpFlightFamilyInfo> families, IEnumerable<CpFlightModuleInfo> modules)
        {
            Families = (families ?? throw new ArgumentNullException(nameof(families))).ToList();
            Modules = (modules ?? throw new ArgumentNullException(nameof(modules))).ToList();
        }
    }
}
