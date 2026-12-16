using Microsoft.VisualStudio.TestTools.UnitTesting;
using MobiFlight;
using MobiFlight.Base;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MobiFlightUnitTests.MobiFlight.Joysticks.CpFlight
{
    [TestClass]
    public class CpFlightMcp737elTests
    {
        private const string DefinitionPath = "src/MobiFlightConnector/Joysticks/cpflight/cpflight_mcp737el.joystick.json";

        /// <summary>Fake serial port: tests queue panel output and read back what the host wrote.</summary>
        private sealed class FakePort : ICpFlightTransport
        {
            private readonly Queue<byte[]> _incoming = new();

            public List<string> Written { get; } = new();
            public bool IsOpen { get; private set; }
            public int OpenCount { get; private set; }

            public void Receive(params string[] messages)
            {
                var sb = new StringBuilder();
                foreach (var m in messages) sb.Append(m).Append('\0');
                _incoming.Enqueue(Encoding.ASCII.GetBytes(sb.ToString()));
            }

            public void Unplug() => IsOpen = false;

            public void Open()
            {
                IsOpen = true;
                OpenCount++;
            }

            public int Read(byte[] buffer)
            {
                if (_incoming.Count == 0) return 0;
                var chunk = _incoming.Dequeue();
                Array.Copy(chunk, buffer, chunk.Length);
                return chunk.Length;
            }

            public void Write(byte[] data) => Written.Add(Encoding.ASCII.GetString(data).Replace("\0", "\\0"));

            public void Close() => IsOpen = false;

            public void Dispose() => IsOpen = false;
        }

        private FakePort _port;
        private DateTime _now;
        private JoystickDefinition _definition;
        private CpFlightDeviceDescription _device;
        private CpFlightMcp737el _panel;
        private List<InputEventArgs> _events;

        private const string DeviceFolder = "src/MobiFlightConnector/Joysticks/cpflight";

        /// <summary>Reads the shipped mcp737el.cpflight.json, the same file the program loads at start-up.</summary>
        private static CpFlightDeviceDescription LoadDeviceDescription()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, DeviceFolder)))
            {
                dir = dir.Parent;
            }

            Assert.IsNotNull(dir, $"Cannot find {DeviceFolder} above {AppContext.BaseDirectory}");
            var problems = new List<string>();
            var devices = CpFlightDeviceDescriptionLoader.LoadFolder(Path.Combine(dir.FullName, DeviceFolder), problems);
            Assert.IsEmpty(problems, string.Join(" ", problems));
            return devices.Single(device => device.Model == Mcp737elModel.ModelName);
        }

        private static JoystickDefinition LoadDefinition()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, DefinitionPath)))
            {
                dir = dir.Parent;
            }

            Assert.IsNotNull(dir, $"Cannot find {DefinitionPath} above {AppContext.BaseDirectory}");
            var json = File.ReadAllText(Path.Combine(dir.FullName, DefinitionPath));
            return JsonConvert.DeserializeObject<JoystickDefinition>(json);
        }

        [TestInitialize]
        public void Setup()
        {
            _port = new FakePort();
            _now = new DateTime(2026, 10, 25, 12, 0, 0, DateTimeKind.Utc);
            _definition = LoadDefinition();
            _device = LoadDeviceDescription();
            var endpoint = new CpFlightEndpoint { Name = "1", Model = Mcp737elModel.ModelName, Port = "COM5" };
            _panel = new CpFlightMcp737el(_definition, endpoint, _port, () => _now, _device);
            _events = new List<InputEventArgs>();
            _panel.OnButtonPressed += (s, e) => _events.Add(e);
        }

        private void Step(int ms, params string[] messages)
        {
            _now = _now.AddMilliseconds(ms);
            if (messages.Length > 0) _port.Receive(messages);
            _panel.Update();
        }

        // Times from the probe runs: identity at once, CHIAVE and MOD485 after ~5.5 s, the state dump ~2 s later.
        private void StartUntilManifest()
        {
            _panel.Connect(IntPtr.Zero);
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
        }

        private void StartUntilDumpComplete()
        {
            StartUntilManifest();
            Step(1960, "K038", "K041");
            Step(32, "K020", "K017", "V06 359");
            Step(600);
        }

        private string ButtonName(int id) => _definition.Inputs.First(i => i.Id == id && i.Type == JoystickDeviceType.Button).Name;

        #region Definition

        [TestMethod]
        public void Definition_ShouldMapEveryOutputToAKnownCommand_WhenLoaded()
        {
            // Arrange
            var ledIds = _definition.Outputs.Where(o => o.Type != "LcdDisplay").Select(o => o.Id);
            var displayIds = _definition.Outputs.Where(o => o.Type == "LcdDisplay").Select(o => o.Id);

            // Act
            var unknownLeds = ledIds.Where(id => _device.FindOutput(id) == null).ToList();
            var unknownDisplays = displayIds.Where(id => _device.FindDisplayById(id) == null).ToList();

            // Assert
            Assert.IsEmpty(unknownLeds);
            Assert.IsEmpty(unknownDisplays);
            Assert.HasCount(6, displayIds.ToList());
        }

        [TestMethod]
        public void Definition_ShouldUseAxisIds48To54_WhenLoaded()
        {
            // Arrange
            // Act
            var axisIds = _definition.Inputs.Where(i => i.Type == JoystickDeviceType.Axis).Select(i => i.Id).OrderBy(i => i).ToList();

            // Assert
            // 48 to 53 are the six knob windows (V01 to V06); 54 is the bank angle selector (V09).
            CollectionAssert.AreEqual(new[] { 48, 49, 50, 51, 52, 53, 54 }, axisIds);
        }

        #endregion

        #region Inputs

        [TestMethod]
        public void Update_ShouldRaisePressThenRelease_WhenMomentaryKeyArrives()
        {
            // Arrange
            StartUntilDumpComplete();
            _events.Clear();

            // Act
            Step(500, "K021");
            var afterFirstUpdate = _events.ToList();
            Step(20);

            // Assert
            Assert.HasCount(1, afterFirstUpdate);
            Assert.AreEqual((double)MobiFlightButton.InputEvent.PRESS, afterFirstUpdate[0].Value);
            Assert.AreEqual(ButtonName(21), afterFirstUpdate[0].Device.Name);
            Assert.HasCount(2, _events);
            Assert.AreEqual((double)MobiFlightButton.InputEvent.RELEASE, _events[1].Value);
        }

        [TestMethod]
        public void Update_ShouldRaisePressOnlyForSwitchesThatAreOn_WhenStartupDumpArrives()
        {
            // Arrange
            _events.Clear();

            // Act
            StartUntilDumpComplete();

            // Assert
            Assert.HasCount(1, _events);
            Assert.AreEqual(ButtonName(17), _events[0].Device.Name);
            Assert.AreEqual((double)MobiFlightButton.InputEvent.PRESS, _events[0].Value);
        }

        [TestMethod]
        public void Update_ShouldRaiseRelease_WhenSwitchIsTurnedOff()
        {
            // Arrange
            StartUntilDumpComplete();
            _events.Clear();

            // Act
            Step(500, "K018");

            // Assert
            Assert.HasCount(1, _events);
            Assert.AreEqual(ButtonName(17), _events[0].Device.Name);
            Assert.AreEqual((double)MobiFlightButton.InputEvent.RELEASE, _events[0].Value);
        }

        [TestMethod]
        public void Update_ShouldRaiseAnalogValue_WhenKnobIsTurned()
        {
            // Arrange
            StartUntilDumpComplete();
            _events.Clear();
            var axis = _definition.Inputs.First(i => i.Id == 49);

            // Act
            Step(500, "V02 .78");

            // Assert
            Assert.HasCount(1, _events);
            Assert.AreEqual(DeviceType.AnalogInput, _events[0].InputType);
            Assert.AreEqual(axis.Name, _events[0].Device.Name);
            Assert.AreEqual(0.78, _events[0].Value, 0.0001);
        }

        [TestMethod]
        public void Definition_ShouldGiveEveryInputAName_WhenJoystickDefinitionIsRead()
        {
            // Arrange: reading the Name of an axis with an id that MobiFlight cannot map throws, and that stops MobiFlight starting.
            var inputs = _definition.Inputs;

            // Act
            var names = inputs.Select(input => input.Name).ToList();

            // Assert
            Assert.HasCount(inputs.Count, names);
            Assert.IsTrue(names.All(name => !string.IsNullOrEmpty(name)));
        }

        [TestMethod]
        public void Update_ShouldRaiseBankAngleValue_WhenBankAngleKnobIsTurned()
        {
            // Arrange: the panel reports the bank angle limit as V09 while HDG SEL is held and the heading knob is turned.
            StartUntilDumpComplete();
            _events.Clear();
            var bankAngleAxis = _definition.Inputs.First(i => i.Label == "BANK ANGLE");

            // Act
            Step(500, "V0925");

            // Assert
            Assert.HasCount(1, _events);
            Assert.AreEqual(DeviceType.AnalogInput, _events[0].InputType);
            Assert.AreEqual(bankAngleAxis.Name, _events[0].Device.Name);
            Assert.AreEqual(25, _events[0].Value, 0.0001);
        }

        [TestMethod]
        public void Retrigger_ShouldNotRaiseKnobValues_WhenKnobWasTurnedBefore()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(500, "V02 .78");
            _events.Clear();

            // Act
            _panel.Retrigger();
            Step(20);

            // Assert
            Assert.IsFalse(_events.Any(e => e.InputType == DeviceType.AnalogInput));
        }

        #endregion

        #region Outputs

        [TestMethod]
        public void SetOutputDeviceState_ShouldSendLedOnlyAfterReady_WhenSetBeforeStartup()
        {
            // Arrange
            _panel.Connect(IntPtr.Zero);
            _panel.SetOutputDeviceState("N1", 1);
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
            var beforeReady = _port.Written.ToList();

            // Act
            Step(1960, "K038", "K041");

            // Assert
            CollectionAssert.DoesNotContain(beforeReady, "L0121");
            CollectionAssert.Contains(_port.Written, "L0121");
        }

        [TestMethod]
        public void SetOutputDeviceState_ShouldSendLedOnce_WhenStateDoesNotChange()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetOutputDeviceState("N1", 1);
            _panel.UpdateOutputDeviceStates();

            // Act
            _panel.SetOutputDeviceState("N1", 1);
            _panel.UpdateOutputDeviceStates();

            // Assert
            Assert.AreEqual(1, _port.Written.Count(w => w == "L0121"));
        }

        [TestMethod]
        public void SetOutputDeviceState_ShouldSendBatteryOnlyOnChange_WhenCycledColdAndDark()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetOutputDeviceState("BATTERY", 1);
            _panel.UpdateOutputDeviceStates();
            var afterLit = _port.Written.ToList();

            // Act
            _panel.SetOutputDeviceState("BATTERY", 0);
            _panel.UpdateOutputDeviceStates();

            // Assert
            CollectionAssert.DoesNotContain(afterLit, "L1195");
            CollectionAssert.DoesNotContain(afterLit, "L0195");
            CollectionAssert.Contains(_port.Written, "L1195");
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldSendDisplayCommand_WhenPanelIsReady()
        {
            // Arrange
            StartUntilDumpComplete();

            // Act
            _panel.SetLcdDisplay("LCD HEADING", "90");
            _panel.UpdateOutputDeviceStates();

            // Assert
            Assert.IsTrue(_port.Written.Any(w => w.StartsWith("V03")), string.Join(",", _port.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldSendSameValueAgain_WhenKnobChangedTheWindowAndHoldHasPassed()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetLcdDisplay("LCD HEADING", "90");
            _panel.UpdateOutputDeviceStates();
            Step(500, "V03 012");

            // Act
            _panel.SetLcdDisplay("LCD HEADING", "90");
            Step(600);

            // Assert
            Assert.AreEqual(2, _port.Written.Count(w => w == "V03 090"), string.Join(",", _port.Written));
        }

        [TestMethod]
        public void KnobTurn_ShouldNotBeUndone_WhenNoConfigIsRunning()
        {
            // Arrange: a config ran and wrote the heading, then stopped.
            StartUntilDumpComplete();
            _panel.SetLcdDisplay("LCD HEADING", "90");
            _panel.UpdateOutputDeviceStates();
            _panel.Stop();

            // Act: the pilot turns the heading knob while MobiFlight is not running a config.
            Step(500, "V03 012");
            Step(1000);

            // Assert: the old config value was not written back over the knob.
            Assert.AreEqual(1, _port.Written.Count(w => w == "V03 090"), string.Join(",", _port.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldWriteFirstValueAgain_WhenConfigRunsAgainAfterKnobTurn()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetLcdDisplay("LCD HEADING", "90");
            _panel.UpdateOutputDeviceStates();
            _panel.Stop();
            Step(500, "V03 012");

            // Act: the next run starts with the same value as the previous one.
            _panel.SetLcdDisplay("LCD HEADING", "90");
            Step(600);

            // Assert: the panel shows 012 now, so 090 has to be written again.
            Assert.AreEqual(2, _port.Written.Count(w => w == "V03 090"), string.Join(",", _port.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldNotOverwriteKnob_WhenConfigStillHoldsOldValueDuringHold()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetLcdDisplay("LCD HEADING", "90");
            _panel.UpdateOutputDeviceStates();
            Step(500, "V03 012");

            // Act
            _panel.SetLcdDisplay("LCD HEADING", "90");
            Step(100);

            // Assert
            Assert.AreEqual(1, _port.Written.Count(w => w == "V03 090"), string.Join(",", _port.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldSendKnobValueOnly_WhenConfigCatchesUpViaVariableDuringHold()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetLcdDisplay("LCD HEADING", "90");
            _panel.UpdateOutputDeviceStates();
            Step(500, "V03 012");

            // Act
            Step(100);
            _panel.SetLcdDisplay("LCD HEADING", "12");
            Step(600);

            // Assert
            Assert.AreEqual(1, _port.Written.Count(w => w == "V03 090"), string.Join(",", _port.Written));
            Assert.AreEqual(0, _port.Written.Count(w => w == "V03 012"), string.Join(",", _port.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldNotWriteKnobValueBack_WhenConfigEchoesTheKnob()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(500, "V05+0250");

            // Act
            _panel.SetLcdDisplay("LCD VERTICAL SPEED", "250");
            Step(600);

            // Assert
            Assert.IsFalse(_port.Written.Any(w => w.StartsWith("V05")), string.Join(",", _port.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldWriteValue_WhenConfigDiffersFromKnob()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(500, "V05+0250");

            // Act
            _panel.SetLcdDisplay("LCD VERTICAL SPEED", "300");
            Step(600);

            // Assert
            CollectionAssert.Contains(_port.Written, "V05+0300");
        }

        [TestMethod]
        public void Stop_ShouldTurnLedsOffButKeepBattery_WhenConfigStops()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetOutputDeviceState("N1", 1);
            _panel.UpdateOutputDeviceStates();

            // Act
            _panel.Stop();

            // Assert
            CollectionAssert.Contains(_port.Written, "L1121");
            CollectionAssert.DoesNotContain(_port.Written, "L1195");
        }

        [TestMethod]
        public void Stop_ShouldSendOffAgain_WhenLedWasAlreadyOff()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetOutputDeviceState("N1", 1);
            _panel.UpdateOutputDeviceStates();
            _panel.SetOutputDeviceState("N1", 0);
            _panel.UpdateOutputDeviceStates();
            var offsBefore = _port.Written.Count(w => w == "L1121");

            // Act
            _panel.Stop();

            // Assert
            Assert.AreEqual(offsBefore + 1, _port.Written.Count(w => w == "L1121"));
        }

        [TestMethod]
        public void Leds_ShouldBeSentAgainOnce_AfterTheyChanged()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetOutputDeviceState("LNAV", 1);
            _panel.UpdateOutputDeviceStates();
            _panel.SetOutputDeviceState("LNAV", 0);
            _panel.UpdateOutputDeviceStates();
            var offsBefore = _port.Written.Count(w => w == "L1127");

            // Act
            Step(400);
            Step(400);

            // Assert
            Assert.AreEqual(offsBefore + 1, _port.Written.Count(w => w == "L1127"));
        }

        [TestMethod]
        public void SpeedWindow_ShouldBeWrittenAgain_WhenIasMachModeChanges()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetLcdDisplay("LCD SPEED", "250");
            _panel.UpdateOutputDeviceStates();
            var speedWritesBefore = _port.Written.Count(w => w == "V02 250");

            // Act
            _panel.SetOutputDeviceState("IAS/MACH MODE", 1);
            _panel.UpdateOutputDeviceStates();

            // Assert
            Assert.AreEqual(speedWritesBefore + 1, _port.Written.Count(w => w == "V02 250"));
            var machCommandPosition = _port.Written.ToList().LastIndexOf("L1055");
            var speedCommandPosition = _port.Written.ToList().LastIndexOf("V02 250");
            Assert.IsGreaterThan(machCommandPosition, speedCommandPosition, "The speed value must follow the mode command.");
        }

        [TestMethod]
        public void Windows_ShouldBeBlankedAndShownByTheirOutputs_WhenStateChanges()
        {
            // Arrange
            StartUntilDumpComplete();

            // Act
            _panel.SetOutputDeviceState("SPEED WINDOW", 0);
            _panel.SetOutputDeviceState("V/S WINDOW", 1);
            _panel.UpdateOutputDeviceStates();
            _panel.SetOutputDeviceState("SPEED WINDOW", 1);
            _panel.UpdateOutputDeviceStates();

            // Assert
            CollectionAssert.Contains(_port.Written, "X1002");
            CollectionAssert.Contains(_port.Written, "X1105");
            CollectionAssert.Contains(_port.Written, "X1102");
        }

        [TestMethod]
        public void Stop_ShouldNotBlankWindows_WhenConfigStops()
        {
            // Arrange
            StartUntilDumpComplete();
            _panel.SetOutputDeviceState("SPEED WINDOW", 1);
            _panel.UpdateOutputDeviceStates();

            // Act
            _panel.Stop();

            // Assert
            CollectionAssert.DoesNotContain(_port.Written, "X1002");
        }

        #endregion

        #region Connection

        [TestMethod]
        public void Update_ShouldReopenPortAfterRetryDelay_WhenPanelIsUnplugged()
        {
            // Arrange
            StartUntilDumpComplete();
            _port.Unplug();
            Step(20);
            var opensAfterUnplug = _port.OpenCount;

            // Act
            Step(3100);

            // Assert
            Assert.AreEqual(opensAfterUnplug + 1, _port.OpenCount);
        }

        #endregion
    }
}
