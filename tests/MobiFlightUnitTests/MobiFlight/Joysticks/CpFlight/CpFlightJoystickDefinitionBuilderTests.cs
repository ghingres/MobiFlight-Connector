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

        // One line per entry with every field, so a failing test shows the field that differs.
        private static string Describe(JoystickInput input)
            => $"Id={input.Id} Type={input.Type} Name={input.Name} Label={input.Label}";

        private static string Describe(JoystickOutput output)
            => $"Id={output.Id} Type={output.Type ?? "(none)"} Label={output.Label} Byte={output.Byte} Bit={output.Bit} Cols={output.Cols} Lines={output.Lines}";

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
        public void Build_ShouldUseTheNormalLabelAndComponentAndSkipAWindowWithoutKnob_WhenNoJoystickFieldsAreGiven()
        {
            // Arrange
            var device = new CpFlightDeviceDescription("TEST1", "Test panel",
                [
                    new CpFlightKeyInfo(17, "SWITCH ON", CpFlightKeyKind.SwitchOn),
                    new CpFlightKeyInfo(18, "SWITCH OFF", CpFlightKeyKind.SwitchOff),
                    new CpFlightKeyInfo(21, "N1", CpFlightKeyKind.Momentary)
                ],
                [new CpFlightOutputInfo("N1", 21, CpFlightOutputKind.Led)],
                [new CpFlightDisplayInfo(3, "LCD THREE", "THREE", columns: 3)],
                joystick: new CpFlightJoystickInfo("CPFlight TEST1", 0x0403, 0x6001));

            // Act
            var definition = CpFlightJoystickDefinitionBuilder.Build(device);

            // Assert
            CollectionAssert.AreEqual(new[] { "Button 21", "Button 17" }, definition.Inputs.Select(input => input.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "N1", "SWITCH ON" }, definition.Inputs.Select(input => input.Label).ToArray());
            Assert.AreEqual("N1", definition.Outputs[0].Label);
            Assert.AreEqual((byte)21, definition.Outputs[0].Byte);
            Assert.AreEqual("LCD THREE", definition.Outputs[1].Id);
        }

        #endregion
    }
}
