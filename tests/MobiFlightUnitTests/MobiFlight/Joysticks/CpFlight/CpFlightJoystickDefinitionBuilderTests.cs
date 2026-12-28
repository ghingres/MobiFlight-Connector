using Microsoft.VisualStudio.TestTools.UnitTesting;
using MobiFlight;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Protocol;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MobiFlightUnitTests.MobiFlight.Joysticks.CpFlight
{
    [TestClass]
    public class CpFlightJoystickDefinitionBuilderTests
    {
        private const string DeviceFolder = "src/MobiFlightConnector/Joysticks/cpflight";

        /// <summary>Absolute path of the shipped CPFlight files in the repository.</summary>
        private static string FindDeviceFolder()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, DeviceFolder)))
            {
                directory = directory.Parent;
            }

            Assert.IsNotNull(directory, $"Cannot find {DeviceFolder} above the test folder.");
            return Path.Combine(directory.FullName, DeviceFolder);
        }

        private static CpFlightDeviceDescription LoadDevice(string model)
        {
            List<string> problems = [];
            var devices = CpFlightDeviceDescriptionLoader.LoadFolder(FindDeviceFolder(), problems);
            Assert.IsEmpty(problems, string.Join(" ", problems));
            return devices.Single(device => device.Model == model);
        }

        /// <summary>The saved definition of a model: the hand-written file MobiFlight used before definitions were generated.</summary>
        private static JoystickDefinition LoadSavedDefinition(string fileName)
            => JsonConvert.DeserializeObject<JoystickDefinition>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "assets", "CpFlight", fileName)));

        // One line per entry with every field, so a failing test shows the field that differs. The Byte of an output is left
        // out: the generated definition numbers the outputs itself, and nothing refers to a CPFlight output by its byte.
        private static string Describe(JoystickInput input)
            => $"Id={input.Id} Type={input.Type} Name={input.Name} Label={input.Label}";

        private static string Describe(JoystickOutput output)
            => $"Id={output.Id} Type={output.Type ?? "(none)"} Label={output.Label} Bit={output.Bit} Cols={output.Cols} Lines={output.Lines}";

        #region Shipped device files

        [TestMethod]
        [DataRow("MCP737EL", "cpflight_mcp737el.joystick.json")]
        [DataRow("MCP737NG", "cpflight_mcp737ng.joystick.json")]
        [DataRow("MCP737PRO", "cpflight_mcp737pro.joystick.json")]
        public void Build_ShouldGiveEveryFieldOfTheSavedDefinition_WhenTheDeviceFileIsRead(string model, string definitionFileName)
        {
            // Arrange
            var saved = LoadSavedDefinition(definitionFileName);
            var device = LoadDevice(model);

            // Act
            var generated = CpFlightJoystickDefinitionBuilder.Build(device);

            // Assert: the order counts too, because it is the order the user sees.
            Assert.AreEqual(saved.InstanceName, generated.InstanceName);
            Assert.AreEqual(saved.VendorId, generated.VendorId);
            Assert.AreEqual(saved.ProductId, generated.ProductId);
            Assert.AreEqual(string.Join("\n", saved.Inputs.Select(Describe)), string.Join("\n", generated.Inputs.Select(Describe)));
            Assert.AreEqual(string.Join("\n", saved.Outputs.Select(Describe)), string.Join("\n", generated.Outputs.Select(Describe)));
            CollectionAssert.AreEqual(Enumerable.Range(1, generated.Outputs.Count).ToArray(), generated.Outputs.Select(output => (int)output.Byte).Order().ToArray());
        }

        #endregion

        #region Build

        [TestMethod]
        public void Build_ShouldReturnNull_WhenTheDeviceHasNoJoystickBlock()
        {
            // Arrange
            var device = new CpFlightDeviceDescription("TEST1", "Test panel", keys: [], outputs: [], displays: []);

            // Act
            var definition = CpFlightJoystickDefinitionBuilder.Build(device);

            // Assert
            Assert.IsNull(definition);
        }

        [TestMethod]
        public void Build_ShouldThrow_WhenTheDeviceIsNull()
        {
            // Arrange
            // Act
            // Assert
            Assert.ThrowsExactly<ArgumentNullException>(() => CpFlightJoystickDefinitionBuilder.Build(null));
        }

        [TestMethod]
        public void Build_ShouldNameASwitchByItsGroupAndSkipAWindowWithoutKnob_WhenThereAreNoEncoders()
        {
            // Arrange
            var device = new CpFlightDeviceDescription("TEST1", "Test panel",
                [
                    new CpFlightKeyInfo("K017", "SWITCH ON", CpFlightKeyKind.SwitchOn, 17, "SWITCH"),
                    new CpFlightKeyInfo("K018", "SWITCH OFF", CpFlightKeyKind.SwitchOff, groupLabel: "SWITCH"),
                    new CpFlightKeyInfo("K021", "N1", CpFlightKeyKind.Momentary, 21)
                ],
                [new CpFlightOutputInfo("N1", new Dictionary<int, string> { [0] = "L1121", [1] = "L0121" })],
                [new CpFlightDisplayInfo("V03", "LCD THREE", "THREE", format: new CpFlightDisplayFormat(CpFlightDisplayFormatKind.Degrees))],
                joystick: new CpFlightJoystickInfo("CPFlight TEST1", 0x0403, 0x6001));

            // Act
            var definition = CpFlightJoystickDefinitionBuilder.Build(device);

            // Assert
            CollectionAssert.AreEqual(new[] { "Button 21", "Button 17" }, definition.Inputs.Select(input => input.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "N1", "SWITCH" }, definition.Inputs.Select(input => input.Label).ToArray());
            Assert.AreEqual("N1", definition.Outputs[0].Label);
            Assert.AreEqual((byte)2, definition.Outputs[0].Byte);
            Assert.AreEqual("LCD THREE", definition.Outputs[1].Id);
            Assert.AreEqual((byte)1, definition.Outputs[1].Byte);
            Assert.AreEqual((byte)3, definition.Outputs[1].Cols);
        }

        #endregion
    }
}
