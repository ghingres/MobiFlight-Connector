using MobiFlightCpFlight.Tests;
using Newtonsoft.Json.Linq;

namespace MobiFlightCpFlight.Protocol.Tests
{
    /// <summary>
    /// Tests the *.json.example files. The program skips them, so only these tests notice a mistake in one: they are copied to
    /// a folder of their own without the ".example", next to the real device files, and loaded as if a user had renamed them.
    /// </summary>
    [TestClass]
    public class ExampleFilesTests
    {
        private const string ExampleEnding = ".example";

        private sealed record LoadedExamples(List<CpFlightDeviceDescription> Models, List<CpFlightModuleDevice> Modules, List<string> Problems);

        // Loaded once: the schema library limits the number of checks in one run.
        private static readonly Lazy<LoadedExamples> examples = new(LoadExamples);

        private static string[] ExampleFiles() => Directory.GetFiles(TestDevices.DeviceFolder, "*.json" + ExampleEnding);

        private static LoadedExamples LoadExamples()
        {
            var folder = Directory.CreateTempSubdirectory("cpflight-examples-").FullName;
            try
            {
                // The example configuration takes the place of the real one.
                foreach (var real in Directory.GetFiles(TestDevices.DeviceFolder, "*.json").Where(file => Path.GetFileName(file) != CpFlightFamilyCatalog.FileName))
                {
                    File.Copy(real, Path.Combine(folder, Path.GetFileName(real)));
                }

                foreach (var example in ExampleFiles()) File.Copy(example, Path.Combine(folder, Path.GetFileNameWithoutExtension(example)));

                List<string> problems = [];
                var modules = CpFlightModuleDeviceCatalog.LoadFolder(folder, problems);
                var models = CpFlightDeviceDescriptionLoader.LoadFolder(folder, problems);
                return new LoadedExamples(models, modules, problems);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        // The content without the comment, which is the only thing that may differ between a file and its example.
        private static JObject ReadWithoutComment(string file)
        {
            var content = JObject.Parse(File.ReadAllText(file));
            content.Remove("$comment");
            return content;
        }

        [TestMethod]
        public void Examples_ShouldLoadWithoutProblems_WhenTheyAreRenamed()
        {
            // Act
            var loaded = examples.Value;

            // Assert
            Assert.IsEmpty(loaded.Problems, string.Join(" ", loaded.Problems));
            CollectionAssert.AreEquivalent(new[] { "MCP737EL", "MCP737NG", "MCP737PRO" }, loaded.Models.Select(device => device.Model).ToArray());
        }

        [TestMethod]
        public void Examples_ShouldAllBeLinked_WhenTheExampleConfigurationIsRead()
        {
            // Arrange
            var deviceExamples = ExampleFiles().Select(Path.GetFileNameWithoutExtension).Where(name => name.StartsWith("device."));

            // Act
            var linked = examples.Value.Modules.Select(module => module.Module.Device).ToHashSet();

            // Assert
            Assert.IsEmpty(deviceExamples.Where(name => !linked.Contains(name)));
        }

        [TestMethod]
        public void Examples_ShouldNotExist_WhenTheDeviceHasARealFile()
        {
            // Act: a copy of a real file would have to be changed twice.
            var duplicates = Directory.GetFiles(TestDevices.DeviceFolder, "device.*.json").Where(real => File.Exists(real + ExampleEnding)).Select(Path.GetFileName);

            // Assert
            Assert.IsEmpty(duplicates, "Delete the example of a device that has a real file: " + string.Join(", ", duplicates));
        }

        [TestMethod]
        public void ExampleConfiguration_ShouldOnlyAddLinks_WhenComparedWithTheRealOne()
        {
            // Arrange
            var realFile = Path.Combine(TestDevices.DeviceFolder, CpFlightFamilyCatalog.FileName);
            var real = ReadWithoutComment(realFile);
            var example = ReadWithoutComment(realFile + ExampleEnding);
            var realModules = real["Modules"].ToDictionary(module => (string)module["Id"]);

            // Act: take away what the example adds to a module that has no file yet.
            foreach (var module in example["Modules"].Cast<JObject>().Where(module => realModules[(string)module["Id"]]["Device"] is null))
            {
                module.Remove("Device");
                module.Remove("Placeholders");
            }

            // Assert
            Assert.IsTrue(JToken.DeepEquals(real, example));
        }

        [TestMethod]
        public void ExampleKeys_ShouldReachTheKeyHandling_WhenThePanelSendsThem()
        {
            // Act: a text that the protocol reads as something else, or changes, would never be found as a key.
            var lost = examples.Value.Modules.SelectMany(module => module.Device.Keys)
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
