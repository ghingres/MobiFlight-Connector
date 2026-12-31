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

        /// <summary>
        /// The model a new panel starts with, and the model of a stored panel that names none. The first model of the file
        /// when the file does not say; empty when there are no models.
        /// </summary>
        public string DefaultModel { get; }

        /// <summary>The numbers the instructions of the guided checklist use; the defaults when the file does not say. Never null.</summary>
        public CpFlightChecklistOptions Checklist { get; }

        /// <param name="defaultModel">The model a new panel starts with; null means the first model of the families.</param>
        /// <param name="checklist">The numbers of the guided checklist; null means the defaults.</param>
        public CpFlightConfig(IEnumerable<CpFlightFamilyInfo> families, IEnumerable<CpFlightModuleInfo> modules, string defaultModel = null,
            CpFlightChecklistOptions checklist = null)
        {
            Families = (families ?? throw new ArgumentNullException(nameof(families))).ToList();
            Modules = (modules ?? throw new ArgumentNullException(nameof(modules))).ToList();
            DefaultModel = defaultModel ?? Families.SelectMany(family => family.Models).FirstOrDefault()?.Model ?? string.Empty;
            Checklist = checklist ?? new CpFlightChecklistOptions();
        }
    }
}
