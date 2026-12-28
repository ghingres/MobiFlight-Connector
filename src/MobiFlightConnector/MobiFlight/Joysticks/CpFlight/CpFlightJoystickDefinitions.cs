using MobiFlightCpFlight.Protocol;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// Adds the joystick definitions generated from the CPFlight device files to the ones MobiFlight loaded from disk. The
    /// <c>Mode</c> of a device file's Joystick block decides what happens when a file on disk describes the same
    /// controller. The generated definitions live in memory only and are built again at every start.
    /// </summary>
    internal static class CpFlightJoystickDefinitions
    {
        /// <summary>
        /// Adds a generated definition for every device that needs one. A device that fails is logged and the others still
        /// follow.
        /// </summary>
        /// <param name="definitions">The definitions loaded from disk; changed in place.</param>
        /// <param name="sourceFiles">The file each loaded definition came from, for the log.</param>
        /// <param name="devices">The CPFlight device files.</param>
        /// <param name="log">Receives one line per decision the user may want to know about.</param>
        public static void AddTo(List<JoystickDefinition> definitions, IReadOnlyDictionary<JoystickDefinition, string> sourceFiles,
            IEnumerable<CpFlightDeviceDescription> devices, Action<string, LogSeverity> log)
        {
            ArgumentNullException.ThrowIfNull(definitions);
            ArgumentNullException.ThrowIfNull(sourceFiles);
            ArgumentNullException.ThrowIfNull(devices);
            ArgumentNullException.ThrowIfNull(log);

            foreach (var device in devices)
            {
                try
                {
                    AddDevice(definitions, sourceFiles, device, log);
                }
                catch (Exception ex)
                {
                    log($"CPFlight: no joystick definition could be generated for {device?.Model}: {ex.Message}", LogSeverity.Error);
                }
            }
        }

        private static void AddDevice(List<JoystickDefinition> definitions, IReadOnlyDictionary<JoystickDefinition, string> sourceFiles,
            CpFlightDeviceDescription device, Action<string, LogSeverity> log)
        {
            // Built first, so a device that fails here leaves the definition on disk in place.
            var generated = CpFlightJoystickDefinitionBuilder.Build(device);
            if (generated is null) return;

            var loaded = definitions.Where(definition => definition.InstanceName == generated.InstanceName).ToList();
            if (loaded.Count > 0)
            {
                var files = string.Join(", ", loaded.Select(definition => sourceFiles.TryGetValue(definition, out var file) ? file : "an unknown file"));
                if (device.Joystick.Mode == CpFlightJoystickMode.Use)
                {
                    log($"{generated.InstanceName}: using the joystick definition in {files}, not the one generated from the device file.", LogSeverity.Info);
                    return;
                }

                log($"{generated.InstanceName}: ignoring the joystick definition in {files}, because the device file says Mode override.", LogSeverity.Warn);
                definitions.RemoveAll(loaded.Contains);
            }

            definitions.Add(generated);
            log($"Generated joystick definition for {generated.InstanceName}", LogSeverity.Debug);
        }
    }
}
