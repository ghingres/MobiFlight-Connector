// SWITCHED OFF ON PURPOSE. Everything below is commented out, so it is not compiled and never runs.
//
// The program builds the joystick definitions of the CPFlight panels in memory at every start (see
// CpFlightJoystickDefinitionBuilder and CpFlightJoystickDefinitions), so an edit of a device file always takes effect.
// This class writes those definitions to *.joystick.json files. It is kept for the day all CPFlight devices and what
// they can do are known, and fixed files are wanted.
//
// To use it:
//   1. Remove the "// " in front of every line of the code below.
//   2. Call it once, for example at the end of JoystickManager.AddCpFlightDefinitions:
//        CpFlightJoystickDefinitionWriter.WriteAll(CpFlightDeviceCatalog.All, "GeneratedJoysticks");
//   3. Check the files, then copy them to Joysticks/cpflight.
//   4. Remove the call again.
//
// Do not write straight into the Joysticks folder: with Mode "use" a file there goes before the device file, so from
// then on an edit of the device file no longer reaches MobiFlight.

// using MobiFlightCpFlight.Protocol;
// using Newtonsoft.Json;
// using Newtonsoft.Json.Linq;
// using System;
// using System.Collections.Generic;
// using System.IO;
// using System.Linq;
//
// namespace MobiFlight.Joysticks.CpFlight
// {
//     /// <summary>Writes the generated joystick definitions of the CPFlight panels as <c>*.joystick.json</c> files.</summary>
//     internal static class CpFlightJoystickDefinitionWriter
//     {
//         /// <summary>The schema line of a written file, for a file that is placed in Joysticks/cpflight.</summary>
//         private const string SchemaReference = "../mfjoystick.schema.json";
//
//         /// <summary>
//         /// Writes one file per device that has a Joystick block, for example <c>cpflight_mcp737el.joystick.json</c>.
//         /// An existing file is never overwritten. A file that cannot be written is logged and the others still follow.
//         /// </summary>
//         /// <param name="devices">The device files to write a definition for, normally CpFlightDeviceCatalog.All.</param>
//         /// <param name="folder">The folder to write to; it is created when it does not exist.</param>
//         /// <returns>The paths of the files that were written.</returns>
//         public static List<string> WriteAll(IEnumerable<CpFlightDeviceDescription> devices, string folder)
//         {
//             ArgumentNullException.ThrowIfNull(devices);
//             ArgumentException.ThrowIfNullOrEmpty(folder);
//
//             List<string> written = [];
//             foreach (var device in devices)
//             {
//                 try
//                 {
//                     var definition = CpFlightJoystickDefinitionBuilder.Build(device);
//                     if (definition is null) continue;
//
//                     var fileName = $"cpflight_{device.Model.ToLowerInvariant()}.joystick.json";
//                     var filePath = Path.Combine(folder, fileName);
//                     if (File.Exists(filePath))
//                     {
//                         Log.Instance.log($"CPFlight: {fileName} already exists and was not overwritten.", LogSeverity.Warn);
//                         continue;
//                     }
//
//                     Directory.CreateDirectory(folder);
//                     File.WriteAllText(filePath, ToJson(definition));
//                     written.Add(filePath);
//                     Log.Instance.log($"CPFlight: wrote the joystick definition {fileName}.", LogSeverity.Info);
//                 }
//                 catch (Exception ex)
//                 {
//                     Log.Instance.log($"CPFlight: the joystick definition of {device.Model} could not be written: {ex.Message}", LogSeverity.Error);
//                 }
//             }
//
//             return written;
//         }
//
//         /// <summary>The text of a definition file. Fields that do not apply are left out, as in MobiFlight's own files.</summary>
//         public static string ToJson(JoystickDefinition definition)
//         {
//             ArgumentNullException.ThrowIfNull(definition);
//
//             return new JObject
//             {
//                 ["$schema"] = SchemaReference,
//                 ["InstanceName"] = definition.InstanceName,
//                 ["VendorId"] = $"0x{definition.VendorId:X4}",
//                 ["ProductId"] = $"0x{definition.ProductId:X4}",
//                 ["Inputs"] = new JArray(definition.Inputs.Select(input => new JObject
//                 {
//                     ["Id"] = input.Id,
//                     ["Type"] = input.Type.ToString(),
//                     ["Label"] = input.Label
//                 })),
//                 ["Outputs"] = new JArray(definition.Outputs.Select(ToJson))
//             }.ToString(Formatting.Indented);
//         }
//
//         private static JObject ToJson(JoystickOutput output)
//         {
//             var entry = new JObject { ["Id"] = output.Id };
//             if (output.Type is not null) entry["Type"] = output.Type;
//             entry["Label"] = output.Label;
//             entry["Byte"] = output.Byte;
//             if (output.Cols > 0) entry["Cols"] = output.Cols;
//             if (output.Lines > 0) entry["Lines"] = output.Lines;
//             return entry;
//         }
//     }
// }
