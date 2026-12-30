using MobiFlightCpFlight.Tests;

namespace MobiFlightCpFlight.Protocol.Tests
{
    /// <summary>Tests the shipped device files of the chained modules together, and the comments a device file can have.</summary>
    [TestClass]
    public class ShippedModuleFilesTests
    {
        [TestMethod]
        public void ShippedKeys_ShouldReachTheKeyHandling_WhenThePanelSendsThem()
        {
            // Act: a text that the protocol reads as something else, or changes, would never be found as a key.
            var lost = CpFlightModuleDeviceCatalog.LoadFolder(TestDevices.DeviceFolder, []).SelectMany(module => module.Device.Keys)
                .SelectMany(key => new[] { key.Command, key.ReleaseCommand }).Where(command => command is not null)
                .Where(command => CpFlightMcp737Protocol.Parse(command) is var message
                    && (message.Raw != command || message.Kind is not (CpFlightMessageKind.Unknown or CpFlightMessageKind.Key or CpFlightMessageKind.OffsetValue)));

            // Assert
            Assert.IsEmpty(lost);
        }

        [TestMethod]
        public void Parse_ShouldIgnoreComments_WhenADeviceFileHasThem()
        {
            // Arrange
            var schema = CpFlightDeviceDescriptionLoader.LoadSchema(Path.Combine(TestDevices.DeviceFolder, CpFlightDeviceDescriptionLoader.SchemaFileName));
            var module = new CpFlightModuleInfo("NAV1", "NAV", "device.nav.json", new Dictionary<string, string> { ["Name"] = "NAV1" });
            const string json = """
                // A comment before the file, with a {Mark}.
                {
                  "Model": "NAV737", // after a value
                  "Label": "NAV {Name}",
                  /* over
                     two lines */
                  "Keys": [
                    // {"Command": "Z00099", "Button": 9, "Label": "OFF", "Kind": "Momentary"},
                    {"Command": "Z00020", "Button": 1, "Label": "TEST", "Kind": "Momentary"}
                  ]
                }
                """;

            // Act
            var device = CpFlightDeviceDescriptionLoader.Parse(json, schema, "device.nav.json", module);

            // Assert
            Assert.AreEqual("NAV NAV1", device.Label);
            Assert.AreEqual("Z00020", device.Keys.Single().Command);
        }
    }
}
