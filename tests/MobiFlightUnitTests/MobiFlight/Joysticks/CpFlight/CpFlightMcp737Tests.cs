using Microsoft.VisualStudio.TestTools.UnitTesting;
using MobiFlight;
using MobiFlight.Base;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using MobiFlightCpFlight.Values;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MobiFlightUnitTests.MobiFlight.Joysticks.CpFlight
{
    [TestClass]
    public class CpFlightMcp737Tests
    {
        /// <summary>Fake serial port: tests queue panel output and read back what the host wrote.</summary>
        private sealed class FakePort : ICpFlightTransport
        {
            private readonly Queue<byte[]> incoming = new();

            public List<string> Written { get; } = new();
            public bool IsOpen { get; private set; }
            public int OpenCount { get; private set; }
            /// <summary>When set, Dispose throws, as a serial port does when its USB device vanished.</summary>
            public bool ThrowOnDispose { get; set; }

            public void Receive(params string[] messages)
            {
                var sb = new StringBuilder();
                foreach (var m in messages) sb.Append(m).Append('\0');
                incoming.Enqueue(Encoding.ASCII.GetBytes(sb.ToString()));
            }

            public void Unplug() => IsOpen = false;

            public void Open()
            {
                IsOpen = true;
                OpenCount++;
            }

            public int Read(byte[] buffer)
            {
                if (incoming.Count == 0) return 0;
                var chunk = incoming.Dequeue();
                Array.Copy(chunk, buffer, chunk.Length);
                return chunk.Length;
            }

            public void Write(byte[] data) => Written.Add(Encoding.ASCII.GetString(data).Replace("\0", "\\0"));

            public void Close() => IsOpen = false;

            public void Dispose()
            {
                IsOpen = false;
                if (ThrowOnDispose) throw new IOException("The port no longer exists.");
            }
        }

        private FakePort fakePort;
        private DateTime currentTime;
        private JoystickDefinition joystickDefinition;
        private CpFlightDeviceDescription deviceDescription;
        private CpFlightMcp737 panelUnderTest;
        private List<InputEventArgs> receivedEvents;

        private const string DeviceFolder = "src/MobiFlightConnector/Joysticks/cpflight";

        // Read once for the whole class: a description never changes, and the schema library stops validating after 1,000
        // checks in one test run, which would make the tests of the other definition files fail.
        private static readonly Lazy<List<CpFlightDeviceDescription>> shippedDevices = new(ReadShippedDevices);

        /// <summary>The shipped device.mcp737el.json, the same file the program loads at start-up.</summary>
        private static CpFlightDeviceDescription LoadDeviceDescription()
            => LoadAllDeviceDescriptions().Single(device => device.Model == CpFlightMcp737Models.El);

        /// <summary>The joystick definition of the EL, generated from its device file as the program does.</summary>
        private static JoystickDefinition LoadDefinition() => CpFlightJoystickDefinitionBuilder.Build(LoadDeviceDescription());

        [TestInitialize]
        public void Setup()
        {
            fakePort = new FakePort();
            currentTime = new DateTime(2026, 10, 25, 12, 0, 0, DateTimeKind.Utc);
            joystickDefinition = LoadDefinition();
            deviceDescription = LoadDeviceDescription();
            var endpoint = new CpFlightEndpoint { Name = "1", Model = CpFlightMcp737Models.El, Port = "COM5" };
            panelUnderTest = new CpFlightMcp737(joystickDefinition, endpoint, fakePort, () => currentTime, deviceDescription);
            receivedEvents = new List<InputEventArgs>();
            panelUnderTest.OnButtonPressed += (s, e) => receivedEvents.Add(e);
        }

        private void Step(int ms, params string[] messages)
        {
            currentTime = currentTime.AddMilliseconds(ms);
            if (messages.Length > 0) fakePort.Receive(messages);
            panelUnderTest.Update();
        }

        // Times from the probe runs: identity at once, CHIAVE and MOD485 after ~5.5 s, the state dump ~2 s later.
        private void StartUntilManifest(string modelLine = "CPMCP737EL116")
        {
            panelUnderTest.Connect(IntPtr.Zero);
            Step(35, "KCPF");
            Step(15, modelLine);
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
        }

        private void StartUntilDumpComplete(string modelLine = "CPMCP737EL116")
        {
            StartUntilManifest(modelLine);
            Step(1960, "K038", "K041");
            Step(32, "K020", "K017", "V06 359");
            Step(600);
        }

        private string ButtonName(int id) => joystickDefinition.Inputs.First(i => i.Id == id && i.Type == JoystickDeviceType.Button).Name;

        #region TCP/IP connection

        /// <summary>
        /// Fake TCP/IP transport: opening is a task the test completes or fails, like a real connection that takes time.
        /// </summary>
        private sealed class FakeTcpPort : ICpFlightTransport, ICpFlightAsyncOpen
        {
            public TaskCompletionSource OpenCompletion { get; private set; } = new();
            public List<string> Written { get; } = new();
            public bool IsOpen { get; private set; }
            public int OpenAsyncCount { get; private set; }
            public int OpenCount { get; private set; }

            public Task OpenAsync()
            {
                OpenAsyncCount++;
                OpenCompletion = new TaskCompletionSource();
                return OpenCompletion.Task;
            }

            /// <summary>The connection is made: the next poll may start the session.</summary>
            public void FinishConnecting()
            {
                IsOpen = true;
                OpenCompletion.SetResult();
            }

            public void FailConnecting(string message)
                => OpenCompletion.SetException(new CpFlightConnectException(CpFlightConnectStage.Connect, message));

            public void Open() => OpenCount++;

            public int Read(byte[] buffer) => 0;

            public void Write(byte[] data) => Written.Add(Encoding.ASCII.GetString(data).Replace("\0", "\\0"));

            public void Close() => IsOpen = false;

            public void Dispose() => IsOpen = false;
        }

        private FakeTcpPort tcpPort;
        private CpFlightMcp737 tcpPanel;

        private void CreateTcpPanel()
        {
            tcpPort = new FakeTcpPort();
            var endpoint = new CpFlightEndpoint
            {
                Name = "1",
                Model = "MCP737PRO",
                Type = CpFlightEndpointType.Tcp,
                Host = "192.168.1.40",
                TcpPort = 4500,
            };
            var device = LoadAllDeviceDescriptions().Single(d => d.Model == "MCP737PRO");
            tcpPanel = new CpFlightMcp737(LoadDefinitionFor("MCP737PRO"), endpoint, tcpPort, () => currentTime, device);
        }

        private void StepTcp(int ms)
        {
            currentTime = currentTime.AddMilliseconds(ms);
            tcpPanel.Update();
        }

        [TestMethod]
        public void Update_ShouldStartTheConnectionOnceAndNotTheSession_WhileTheTcpConnectionIsOpening()
        {
            // Arrange
            CreateTcpPanel();
            tcpPanel.Connect(IntPtr.Zero);

            // Act
            StepTcp(100);
            StepTcp(100);

            // Assert: one connection attempt is running, and nothing was sent yet
            Assert.AreEqual(1, tcpPort.OpenAsyncCount);
            Assert.AreEqual(0, tcpPort.OpenCount);
            Assert.IsEmpty(tcpPort.Written);
        }

        [TestMethod]
        public void Update_ShouldStartTheSessionAndSendQ001_WhenTheTcpConnectionIsReady()
        {
            // Arrange
            CreateTcpPanel();
            tcpPanel.Connect(IntPtr.Zero);
            tcpPort.FinishConnecting();

            // Act
            StepTcp(100);

            // Assert
            Assert.AreEqual(1, tcpPort.OpenCount);
            Assert.Contains("Q001\\0", tcpPort.Written);
        }

        [TestMethod]
        public void Update_ShouldWaitForTheRetryDelayAndTryAgain_WhenTheTcpConnectionFailed()
        {
            // Arrange
            CreateTcpPanel();
            tcpPanel.Connect(IntPtr.Zero);
            tcpPort.FailConnecting("refused");

            // Act
            StepTcp(100);
            var attemptsRightAfterTheFailure = tcpPort.OpenAsyncCount;
            StepTcp(3500);

            // Assert: no session was started, and a new attempt began after the delay
            Assert.AreEqual(1, attemptsRightAfterTheFailure);
            Assert.AreEqual(2, tcpPort.OpenAsyncCount);
            Assert.AreEqual(0, tcpPort.OpenCount);
            Assert.IsEmpty(tcpPort.Written);
        }

        #endregion

        #region Models

        // Logged lines are collected here so a test can look at the warnings the panel writes.
        private sealed class CapturingAppender : ILogAppender
        {
            public List<(string Message, LogSeverity Severity)> Lines { get; } = new();

            public void log(string message, LogSeverity severity) => Lines.Add((message, severity));
        }

        private static List<CpFlightDeviceDescription> LoadAllDeviceDescriptions() => shippedDevices.Value;

        private static List<CpFlightDeviceDescription> ReadShippedDevices()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, DeviceFolder)))
            {
                dir = dir.Parent;
            }

            Assert.IsNotNull(dir, $"Cannot find {DeviceFolder} above {AppContext.BaseDirectory}");
            List<string> problems = [];
            var devices = CpFlightDeviceDescriptionLoader.LoadFolder(Path.Combine(dir.FullName, DeviceFolder), problems);
            Assert.IsEmpty(problems, string.Join(" ", problems));
            return devices;
        }

        private static JoystickDefinition LoadDefinitionFor(string model)
            => CpFlightJoystickDefinitionBuilder.Build(LoadAllDeviceDescriptions().Single(device => device.Model == model));

        // Runs the panel up to a finished startup dump with the log switched on, and returns the lines it logged.
        private List<(string Message, LogSeverity Severity)> LogOfStartupReporting(string reportedModelLine)
        {
            var appender = new CapturingAppender();
            var log = Log.Instance;
            var originalEnabled = log.Enabled;
            var originalSeverity = log.Severity;
            log.ClearAppenders();
            log.AddAppender(appender);
            log.Enabled = true;
            log.Severity = LogSeverity.Info;
            try
            {
                StartUntilDumpComplete(reportedModelLine);
            }
            finally
            {
                log.ClearAppenders();
                log.Enabled = originalEnabled;
                log.Severity = originalSeverity;
            }

            return appender.Lines;
        }

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        [DataRow("MCP737PRO")]
        public void Definition_ShouldBeNamedAfterTheModelAndMapEveryOutput_WhenShippedForAModel(string model)
        {
            // Arrange
            var definition = LoadDefinitionFor(model);
            var device = LoadAllDeviceDescriptions().Single(d => d.Model == model);

            // Act
            var unknownOutputs = definition.Outputs
                .Where(o => o.Type == "LcdDisplay" ? device.FindDisplayById(o.Id) is null : device.FindOutput(o.Id) is null)
                .Select(o => o.Id)
                .ToList();

            // Assert
            Assert.AreEqual(CpFlightMcp737.DefinitionNameFor(model), definition.InstanceName);
            Assert.IsEmpty(unknownOutputs);
        }

        [TestMethod]
        [DataRow("CPFlight MCP737EL", true)]
        [DataRow("CPFlight MCP737NG", true)]
        [DataRow("CPFlight MCP737PRO", true)]
        [DataRow("Bravo Throttle Quadrant", false)]
        [DataRow(null, false)]
        public void IsCpFlightDefinition_ShouldRecognizeCpFlightDefinitionsOnly_WhenNamesAreChecked(string instanceName, bool expected)
        {
            // Arrange
            // Act
            var result = CpFlightMcp737.IsCpFlightDefinition(instanceName);

            // Assert
            Assert.AreEqual(expected, result);
        }

        [TestMethod]
        public void Constructor_ShouldLookUpTheDescriptionOfTheEndpointModel_WhenNoDescriptionIsGiven()
        {
            // Arrange
            CpFlightDeviceCatalog.Use(LoadAllDeviceDescriptions());
            try
            {
                var endpoint = new CpFlightEndpoint { Name = "1", Model = "MCP737PRO", Port = "COM5" };

                // Act
                var panel = new CpFlightMcp737(LoadDefinitionFor("MCP737PRO"), endpoint, fakePort, () => currentTime);

                // Assert
                Assert.AreEqual("CPFlight MCP737PRO", panel.Name);
                Assert.AreEqual("JS-CPFLIGHT-MCP737PRO-1", panel.Serial);
            }
            finally
            {
                CpFlightDeviceCatalog.Reload();
            }
        }

        [TestMethod]
        public void Constructor_ShouldThrowAndNameTheModel_WhenNoDescriptionExistsForTheEndpointModel()
        {
            // Arrange
            CpFlightDeviceCatalog.Use([]);
            try
            {
                var endpoint = new CpFlightEndpoint { Name = "1", Model = "MCP737NG", Port = "COM5" };

                // Act
                var exception = Assert.ThrowsExactly<InvalidOperationException>(
                    () => new CpFlightMcp737(LoadDefinitionFor("MCP737NG"), endpoint, fakePort, () => currentTime));

                // Assert
                StringAssert.Contains(exception.Message, "MCP737NG");
            }
            finally
            {
                CpFlightDeviceCatalog.Reload();
            }
        }

        [TestMethod]
        public void Update_ShouldNotWarnAboutTheModel_WhenThePanelReportsTheModelItIsSetUpAs()
        {
            // Arrange
            CpFlightDeviceCatalog.Use(LoadAllDeviceDescriptions());
            try
            {
                // Act
                var lines = LogOfStartupReporting("CPMCP737EL116");

                // Assert
                Assert.IsFalse(lines.Any(line => line.Severity == LogSeverity.Warn && line.Message.Contains("reports model")));
            }
            finally
            {
                CpFlightDeviceCatalog.Reload();
            }
        }

        [TestMethod]
        public void Update_ShouldWarnOnceAndKeepWorking_WhenThePanelReportsAnotherKnownModel()
        {
            // Arrange
            CpFlightDeviceCatalog.Use(LoadAllDeviceDescriptions());
            try
            {
                // Act
                var lines = LogOfStartupReporting("CPMCP737PRO117");

                // Assert
                var warnings = lines.Where(line => line.Severity == LogSeverity.Warn && line.Message.Contains("reports model")).ToList();
                Assert.HasCount(1, warnings);
                StringAssert.Contains(warnings[0].Message, "MCP737PRO");
                StringAssert.Contains(warnings[0].Message, "set up as MCP737EL");
                StringAssert.Contains(warnings[0].Message, "Select MCP737PRO in the CPFlight panels dialog");
                StringAssert.Contains(string.Join(" ", lines.Select(line => line.Message)), "ready on COM5 (model MCP737PRO, firmware 117)");
            }
            finally
            {
                CpFlightDeviceCatalog.Reload();
            }
        }

        [TestMethod]
        public void Update_ShouldAskForTheModelNameToBeReported_WhenThePanelReportsAnUnknownModel()
        {
            // Arrange
            CpFlightDeviceCatalog.Use(LoadAllDeviceDescriptions());
            try
            {
                // Act
                var lines = LogOfStartupReporting("CPMCP737XYZ123");

                // Assert
                var warning = lines.Single(line => line.Severity == LogSeverity.Warn && line.Message.Contains("reports model"));
                StringAssert.Contains(warning.Message, "MCP737XYZ");
                StringAssert.Contains(warning.Message, "no device description");
            }
            finally
            {
                CpFlightDeviceCatalog.Reload();
            }
        }

        #endregion

        #region Definition

        [TestMethod]
        public void Definition_ShouldMapEveryOutputToAKnownCommand_WhenLoaded()
        {
            // Arrange
            var ledIds = joystickDefinition.Outputs.Where(o => o.Type != "LcdDisplay").Select(o => o.Id);
            var displayIds = joystickDefinition.Outputs.Where(o => o.Type == "LcdDisplay").Select(o => o.Id);

            // Act
            var unknownLeds = ledIds.Where(id => deviceDescription.FindOutput(id) is null).ToList();
            var unknownDisplays = displayIds.Where(id => deviceDescription.FindDisplayById(id) is null).ToList();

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
            var axisIds = joystickDefinition.Inputs.Where(i => i.Type == JoystickDeviceType.Axis).Select(i => i.Id).OrderBy(i => i).ToList();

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
            receivedEvents.Clear();

            // Act
            Step(500, "K021");
            var afterFirstUpdate = receivedEvents.ToList();
            Step(20);

            // Assert
            Assert.HasCount(1, afterFirstUpdate);
            Assert.AreEqual((double)MobiFlightButton.InputEvent.PRESS, afterFirstUpdate[0].Value);
            Assert.AreEqual(ButtonName(21), afterFirstUpdate[0].Device.Name);
            Assert.HasCount(2, receivedEvents);
            Assert.AreEqual((double)MobiFlightButton.InputEvent.RELEASE, receivedEvents[1].Value);
        }

        [TestMethod]
        public void Update_ShouldRaisePressOnlyForSwitchesThatAreOn_WhenStartupDumpArrives()
        {
            // Arrange
            receivedEvents.Clear();

            // Act
            StartUntilDumpComplete();

            // Assert
            Assert.HasCount(1, receivedEvents);
            Assert.AreEqual(ButtonName(17), receivedEvents[0].Device.Name);
            Assert.AreEqual((double)MobiFlightButton.InputEvent.PRESS, receivedEvents[0].Value);
        }

        [TestMethod]
        public void Update_ShouldRaiseRelease_WhenSwitchIsTurnedOff()
        {
            // Arrange
            StartUntilDumpComplete();
            receivedEvents.Clear();

            // Act
            Step(500, "K018");

            // Assert
            Assert.HasCount(1, receivedEvents);
            Assert.AreEqual(ButtonName(17), receivedEvents[0].Device.Name);
            Assert.AreEqual((double)MobiFlightButton.InputEvent.RELEASE, receivedEvents[0].Value);
        }

        [TestMethod]
        public void Update_ShouldRaiseAnalogValue_WhenKnobIsTurned()
        {
            // Arrange
            StartUntilDumpComplete();
            receivedEvents.Clear();
            var axis = joystickDefinition.Inputs.First(i => i.Id == 49);

            // Act
            Step(500, "V02 .78");

            // Assert
            Assert.HasCount(1, receivedEvents);
            Assert.AreEqual(DeviceType.AnalogInput, receivedEvents[0].InputType);
            Assert.AreEqual(axis.Name, receivedEvents[0].Device.Name);
            Assert.AreEqual(0.78, receivedEvents[0].Value, 0.0001);
        }

        [TestMethod]
        public void Definition_ShouldGiveEveryInputAName_WhenJoystickDefinitionIsRead()
        {
            // Arrange: reading the Name of an axis with an id that MobiFlight cannot map throws, and that stops MobiFlight starting.
            var inputs = joystickDefinition.Inputs;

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
            receivedEvents.Clear();
            var bankAngleAxis = joystickDefinition.Inputs.First(i => i.Label == "BANK ANGLE");

            // Act
            Step(500, "V0925");

            // Assert
            Assert.HasCount(1, receivedEvents);
            Assert.AreEqual(DeviceType.AnalogInput, receivedEvents[0].InputType);
            Assert.AreEqual(bankAngleAxis.Name, receivedEvents[0].Device.Name);
            Assert.AreEqual(25, receivedEvents[0].Value, 0.0001);
        }

        [TestMethod]
        [DataRow(200, 400, 1)]
        [DataRow(1000, 400, 0)]
        public void Display_ShouldBeHeldForTheTimeOfTheDeviceFile_WhenAKnobWasTurned(int knobHoldMs, int waitMs, int expectedWrites)
        {
            // Arrange
            var device = new CpFlightDeviceDescription(deviceDescription.Model, deviceDescription.Label, deviceDescription.Keys,
                deviceDescription.Outputs, deviceDescription.Displays, encoders: deviceDescription.Encoders, timing: new CpFlightTimingInfo(knobHoldMs: knobHoldMs));
            var endpoint = new CpFlightEndpoint { Name = "1", Model = CpFlightMcp737Models.El, Port = "COM5" };
            panelUnderTest = new CpFlightMcp737(joystickDefinition, endpoint, fakePort, () => currentTime, device);
            StartUntilDumpComplete();
            Step(500, "V03 012");
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");

            // Act
            Step(waitMs);

            // Assert
            Assert.AreEqual(expectedWrites, fakePort.Written.Count(w => w == "V03 090"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void Name_ShouldFollowTheModelOfThePanel_WhenThereIsNoDefinition()
        {
            // Arrange
            var endpoint = new CpFlightEndpoint { Name = "1", Model = "MCP737NG", Port = "COM5" };

            // Act
            var panel = new CpFlightMcp737(null, endpoint, fakePort, () => currentTime, deviceDescription);

            // Assert
            Assert.AreEqual("CPFlight MCP737NG", panel.Name);
        }

        /// <summary>A panel whose device file has one window (V02) with a knob on the given axis id, with the definition as it is given.</summary>
        private void UsePanelWithOneAxis(int axisId, JoystickDefinition definition)
        {
            var display = new CpFlightDisplayInfo("V02", "LCD SPEED", "IAS/MACH");
            var encoder = new CpFlightEncoderInfo("V02", "IAS/MACH", axisId);
            var device = new CpFlightDeviceDescription(deviceDescription.Model, deviceDescription.Label, deviceDescription.Keys, [], [display], encoders: [encoder]);
            var endpoint = new CpFlightEndpoint { Name = "1", Model = CpFlightMcp737Models.El, Port = "COM5" };
            joystickDefinition = definition;
            panelUnderTest = new CpFlightMcp737(definition, endpoint, fakePort, () => currentTime, device);
            panelUnderTest.OnButtonPressed += (s, e) => receivedEvents.Add(e);
        }

        [TestMethod]
        public void Update_ShouldRaiseTheAxisOfTheDeviceFile_WhenTheAxisIdIsNotTheDisplayIndexPlus47()
        {
            // Arrange
            var axis = new JoystickInput { Id = 55, Type = JoystickDeviceType.Axis, Label = "IAS/MACH" };
            UsePanelWithOneAxis(55, new JoystickDefinition { InstanceName = CpFlightMcp737.DefinitionNameFor(CpFlightMcp737Models.El), Inputs = [axis], Outputs = [] });
            StartUntilDumpComplete();
            receivedEvents.Clear();

            // Act
            Step(500, "V02 250");

            // Assert
            Assert.HasCount(1, receivedEvents);
            Assert.AreEqual(axis.Name, receivedEvents[0].Device.Name);
            Assert.AreEqual(250, receivedEvents[0].Value, 0.0001);
        }

        [TestMethod]
        public void Update_ShouldRaiseNothing_WhenTheDefinitionHasAnAxisTheDeviceFileDoesNotName()
        {
            // Arrange: a joystick file written by hand may list an axis id the device file does not have.
            var axis = new JoystickInput { Id = 49, Type = JoystickDeviceType.Axis, Label = "IAS/MACH" };
            UsePanelWithOneAxis(55, new JoystickDefinition { InstanceName = CpFlightMcp737.DefinitionNameFor(CpFlightMcp737Models.El), Inputs = [axis], Outputs = [] });
            StartUntilDumpComplete();
            receivedEvents.Clear();

            // Act
            Step(500, "V02 250");

            // Assert
            Assert.IsEmpty(receivedEvents);
        }

        [TestMethod]
        public void ScheduleSwitchResend_ShouldRaiseEveryPositionOnce_WhenTheAircraftHadTimeToLoad()
        {
            // Arrange: K037, K017 are the FD switches ON; K041 and K020 are the A/P disengage and A/T switches OFF.
            StartUntilManifest();
            Step(1960, "K037", "K041", "K020", "K017", "V03 120");
            Step(600);
            receivedEvents.Clear();

            // Act
            panelUnderTest.ScheduleSwitchResend();
            Step(4900);
            var beforeTheDelay = receivedEvents.Count;
            Step(200);
            Step(6000);

            // Assert
            Assert.AreEqual(0, beforeTheDelay);
            var positions = receivedEvents.ToDictionary(e => e.Device.Name, e => (MobiFlightButton.InputEvent)(int)e.Value);
            Assert.HasCount(4, positions);
            Assert.AreEqual(MobiFlightButton.InputEvent.PRESS, positions[ButtonName(37)]);
            Assert.AreEqual(MobiFlightButton.InputEvent.PRESS, positions[ButtonName(17)]);
            Assert.AreEqual(MobiFlightButton.InputEvent.RELEASE, positions[ButtonName(40)]);
            Assert.AreEqual(MobiFlightButton.InputEvent.RELEASE, positions[ButtonName(19)]);
        }

        [TestMethod]
        public void ScheduleSwitchResend_ShouldWaitAgain_WhenTheAircraftChangesDuringTheWait()
        {
            // Arrange
            StartUntilDumpComplete();
            receivedEvents.Clear();
            panelUnderTest.ScheduleSwitchResend();
            Step(4000);

            // Act
            panelUnderTest.ScheduleSwitchResend();
            Step(4000);
            var afterTheFirstDelay = receivedEvents.Count;
            Step(1100);

            // Assert
            Assert.AreEqual(0, afterTheFirstDelay);
            Assert.IsNotEmpty(receivedEvents);
        }

        [TestMethod]
        public void CancelSwitchResend_ShouldRaiseNothing_WhenTheConfigStopsDuringTheWait()
        {
            // Arrange
            StartUntilDumpComplete();
            receivedEvents.Clear();
            panelUnderTest.ScheduleSwitchResend();

            // Act
            panelUnderTest.CancelSwitchResend();
            Step(6000);

            // Assert
            Assert.IsEmpty(receivedEvents);
        }

        [TestMethod]
        public void Retrigger_ShouldNotRaiseKnobValues_WhenKnobWasTurnedBefore()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(500, "V02 .78");
            receivedEvents.Clear();

            // Act
            panelUnderTest.Retrigger();
            Step(20);

            // Assert
            Assert.IsFalse(receivedEvents.Any(e => e.InputType == DeviceType.AnalogInput));
        }

        #endregion

        #region Outputs

        [TestMethod]
        public void SetOutputDeviceState_ShouldSendLedOnlyAfterReady_WhenSetBeforeStartup()
        {
            // Arrange
            panelUnderTest.Connect(IntPtr.Zero);
            panelUnderTest.SetOutputDeviceState("N1", 1);
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
            var beforeReady = fakePort.Written.ToList();

            // Act
            Step(1960, "K038", "K041");

            // Assert
            CollectionAssert.DoesNotContain(beforeReady, "L0121");
            CollectionAssert.Contains(fakePort.Written, "L0121");
        }

        [TestMethod]
        public void SetOutputDeviceState_ShouldSendLedOnce_WhenStateDoesNotChange()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetOutputDeviceState("N1", 1);
            panelUnderTest.UpdateOutputDeviceStates();

            // Act
            panelUnderTest.SetOutputDeviceState("N1", 1);
            panelUnderTest.UpdateOutputDeviceStates();

            // Assert
            Assert.AreEqual(1, fakePort.Written.Count(w => w == "L0121"));
        }

        [TestMethod]
        public void SetOutputDeviceState_ShouldSendBatteryOnlyOnChange_WhenCycledColdAndDark()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetOutputDeviceState("BATTERY", 1);
            panelUnderTest.UpdateOutputDeviceStates();
            var afterLit = fakePort.Written.ToList();

            // Act
            panelUnderTest.SetOutputDeviceState("BATTERY", 0);
            panelUnderTest.UpdateOutputDeviceStates();

            // Assert
            CollectionAssert.DoesNotContain(afterLit, "L1195");
            CollectionAssert.DoesNotContain(afterLit, "L0195");
            CollectionAssert.Contains(fakePort.Written, "L1195");
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldSendDisplayCommand_WhenPanelIsReady()
        {
            // Arrange
            StartUntilDumpComplete();

            // Act
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();

            // Assert
            Assert.IsTrue(fakePort.Written.Any(w => w.StartsWith("V03")), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldKeepTheKnobValue_WhenConfigStillWantsTheSameValueAfterTheHold()
        {
            // Arrange: the config wants 090, the pilot turns the knob to 012 and the config keeps asking for 090
            // (for example no simulator is connected, so nothing follows the knob).
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();
            Step(500, "V03 012");

            // Act
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            Step(600);
            Step(1000);

            // Assert: the knob owns the window, so 090 is not written back.
            Assert.AreEqual(1, fakePort.Written.Count(w => w == "V03 090"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldNotWriteTheOldValueBack_WhenKnobIsTurnedRepeatedlyWithoutASimulator()
        {
            // Arrange: the log of 2026-12-23. A run wants heading 000 (value '0') and no simulator is connected.
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "0");
            panelUnderTest.UpdateOutputDeviceStates();
            var writesBefore = fakePort.Written.Count(w => w == "V03 000");

            // Act: the pilot turns the heading knob several times, with the config asking for 000 each cycle.
            foreach (var knobValue in new[] { "V03 022", "V03 023", "V03 030" })
            {
                Step(500, knobValue);
                panelUnderTest.SetLcdDisplay("LCD HEADING", "0");
                Step(600);
            }

            // Assert: 000 was never written back over a knob turn.
            Assert.AreEqual(writesBefore, fakePort.Written.Count(w => w == "V03 000"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldWriteTheNewValue_WhenConfigWantsADifferentValueAfterAKnobTurn()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();
            Step(500, "V03 012");
            Step(600);

            // Act: the config now wants something other than what it wanted at the turn.
            panelUnderTest.SetLcdDisplay("LCD HEADING", "180");
            Step(100);

            // Assert: the config takes the window back.
            CollectionAssert.Contains(fakePort.Written, "V03 180");
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldLetTheConfigTakeTheWindowBackForOneValueOnly_WhenItAsksForTheOldValueAgain()
        {
            // Arrange: the knob owns the window, then the config moves on and later returns to its first value.
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();
            Step(500, "V03 012");
            Step(600);
            panelUnderTest.SetLcdDisplay("LCD HEADING", "180");
            Step(100);

            // Act
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            Step(100);

            // Assert: the second request for 090 is a change, so it is written.
            Assert.AreEqual(2, fakePort.Written.Count(w => w == "V03 090"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SpeedWindow_ShouldBeWrittenAgain_WhenIasMachModeChangesAfterAKnobTurn()
        {
            // Arrange: the knob owns the speed window.
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD SPEED", "250");
            panelUnderTest.UpdateOutputDeviceStates();
            Step(500, "V02 251");
            Step(600);
            var speedWritesBefore = fakePort.Written.Count(w => w == "V02 250");

            // Act: the mode changes, and the panel then shows the stored value of the new mode.
            panelUnderTest.SetOutputDeviceState("IAS/MACH MODE", 1);
            panelUnderTest.UpdateOutputDeviceStates();

            // Assert: the config's value is written after the mode command although the knob owned the window.
            Assert.AreEqual(speedWritesBefore + 1, fakePort.Written.Count(w => w == "V02 250"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldWriteTheValue_WhenAClearedSessionRestartsAfterAKnobTurn()
        {
            // Arrange: the knob owns the window, then the panel is restarted and has forgotten everything.
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();
            Step(500, "V03 012");
            Step(600);
            fakePort.Unplug();
            Step(20);
            Step(3100);

            // Act: the reopened port goes through the startup of a fresh panel again.
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
            Step(1960, "K038", "K041");
            Step(32, "K020", "K017", "V06 359");
            Step(600);

            // Assert: the config's value is written again on the new session (the panel forgot the knob value).
            Assert.AreEqual(2, fakePort.Written.Count(w => w == "V03 090"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void KnobTurn_ShouldNotBeUndone_WhenNoConfigIsRunning()
        {
            // Arrange: a config ran and wrote the heading, then stopped.
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();
            panelUnderTest.Stop();

            // Act: the pilot turns the heading knob while MobiFlight is not running a config.
            Step(500, "V03 012");
            Step(1000);

            // Assert: the old config value was not written back over the knob.
            Assert.AreEqual(1, fakePort.Written.Count(w => w == "V03 090"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldWriteFirstValueAgain_WhenConfigRunsAgainAfterKnobTurn()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();
            panelUnderTest.Stop();
            Step(500, "V03 012");

            // Act: the next run starts with the same value as the previous one.
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            Step(600);

            // Assert: the panel shows 012 now, so 090 has to be written again.
            Assert.AreEqual(2, fakePort.Written.Count(w => w == "V03 090"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldNotOverwriteKnob_WhenConfigStillHoldsOldValueDuringHold()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();
            Step(500, "V03 012");

            // Act
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            Step(100);

            // Assert
            Assert.AreEqual(1, fakePort.Written.Count(w => w == "V03 090"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldSendKnobValueOnly_WhenConfigCatchesUpViaVariableDuringHold()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();
            Step(500, "V03 012");

            // Act
            Step(100);
            panelUnderTest.SetLcdDisplay("LCD HEADING", "12");
            Step(600);

            // Assert
            Assert.AreEqual(1, fakePort.Written.Count(w => w == "V03 090"), string.Join(",", fakePort.Written));
            Assert.AreEqual(0, fakePort.Written.Count(w => w == "V03 012"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldNotWriteKnobValueBack_WhenConfigEchoesTheKnob()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(500, "V05+0250");

            // Act
            panelUnderTest.SetLcdDisplay("LCD VERTICAL SPEED", "250");
            Step(600);

            // Assert
            Assert.IsFalse(fakePort.Written.Any(w => w.StartsWith("V05")), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldWriteValue_WhenConfigDiffersFromKnob()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(500, "V05+0250");

            // Act
            panelUnderTest.SetLcdDisplay("LCD VERTICAL SPEED", "300");
            Step(600);

            // Assert
            CollectionAssert.Contains(fakePort.Written, "V05+0300");
        }

        [TestMethod]
        public void Stop_ShouldTurnLedsOffButKeepBattery_WhenConfigStops()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetOutputDeviceState("N1", 1);
            panelUnderTest.UpdateOutputDeviceStates();

            // Act
            panelUnderTest.Stop();

            // Assert
            CollectionAssert.Contains(fakePort.Written, "L1121");
            CollectionAssert.DoesNotContain(fakePort.Written, "L1195");
        }

        [TestMethod]
        public void Stop_ShouldSendOffAgain_WhenLedWasAlreadyOff()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetOutputDeviceState("N1", 1);
            panelUnderTest.UpdateOutputDeviceStates();
            panelUnderTest.SetOutputDeviceState("N1", 0);
            panelUnderTest.UpdateOutputDeviceStates();
            var offsBefore = fakePort.Written.Count(w => w == "L1121");

            // Act
            panelUnderTest.Stop();

            // Assert
            Assert.AreEqual(offsBefore + 1, fakePort.Written.Count(w => w == "L1121"));
        }

        [TestMethod]
        public void Leds_ShouldBeSentAgainOnce_AfterTheyChanged()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetOutputDeviceState("LNAV", 1);
            panelUnderTest.UpdateOutputDeviceStates();
            panelUnderTest.SetOutputDeviceState("LNAV", 0);
            panelUnderTest.UpdateOutputDeviceStates();
            var offsBefore = fakePort.Written.Count(w => w == "L1127");

            // Act
            Step(400);
            Step(400);

            // Assert
            Assert.AreEqual(offsBefore + 1, fakePort.Written.Count(w => w == "L1127"));
        }

        [TestMethod]
        public void Battery_ShouldBeSentBeforeTheOtherOutputs_WhenItWasSetLast()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetOutputDeviceState("N1", 1);
            panelUnderTest.SetOutputDeviceState("BATTERY", 0);

            // Act
            panelUnderTest.UpdateOutputDeviceStates();

            // Assert
            var batteryPosition = fakePort.Written.IndexOf("L1195");
            var ledPosition = fakePort.Written.IndexOf("L0121");
            Assert.IsGreaterThanOrEqualTo(0, batteryPosition, string.Join(",", fakePort.Written));
            Assert.IsGreaterThan(batteryPosition, ledPosition, string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SpeedWindow_ShouldBeWrittenAgain_WhenIasMachModeChanges()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD SPEED", "250");
            panelUnderTest.UpdateOutputDeviceStates();
            var speedWritesBefore = fakePort.Written.Count(w => w == "V02 250");

            // Act
            panelUnderTest.SetOutputDeviceState("IAS/MACH MODE", 1);
            panelUnderTest.UpdateOutputDeviceStates();

            // Assert
            Assert.AreEqual(speedWritesBefore + 1, fakePort.Written.Count(w => w == "V02 250"));
            var machCommandPosition = fakePort.Written.ToList().LastIndexOf("L1055");
            var speedCommandPosition = fakePort.Written.ToList().LastIndexOf("V02 250");
            Assert.IsGreaterThan(machCommandPosition, speedCommandPosition, "The speed value must follow the mode command.");
        }

        [TestMethod]
        public void Windows_ShouldBeBlankedAndShownByTheirOutputs_WhenStateChanges()
        {
            // Arrange
            StartUntilDumpComplete();

            // Act
            panelUnderTest.SetOutputDeviceState("SPEED WINDOW", 0);
            panelUnderTest.SetOutputDeviceState("V/S WINDOW", 1);
            panelUnderTest.UpdateOutputDeviceStates();
            panelUnderTest.SetOutputDeviceState("SPEED WINDOW", 1);
            panelUnderTest.UpdateOutputDeviceStates();

            // Assert
            CollectionAssert.Contains(fakePort.Written, "X1002");
            CollectionAssert.Contains(fakePort.Written, "X1105");
            CollectionAssert.Contains(fakePort.Written, "X1102");
        }

        [TestMethod]
        public void Stop_ShouldNotBlankWindows_WhenConfigStops()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetOutputDeviceState("SPEED WINDOW", 1);
            panelUnderTest.UpdateOutputDeviceStates();

            // Act
            panelUnderTest.Stop();

            // Assert
            CollectionAssert.DoesNotContain(fakePort.Written, "X1002");
        }

        #endregion

        #region Connection

        [TestMethod]
        public void Update_ShouldReopenPortAfterRetryDelay_WhenPanelIsUnplugged()
        {
            // Arrange
            StartUntilDumpComplete();
            fakePort.Unplug();
            Step(20);
            var opensAfterUnplug = fakePort.OpenCount;

            // Act
            Step(3100);

            // Assert
            Assert.AreEqual(opensAfterUnplug + 1, fakePort.OpenCount);
        }

        #endregion

        #region Exceptions

        [TestMethod]
        public void Update_ShouldRaiseTheRemainingEvents_WhenAnInputHandlerThrows()
        {
            // Arrange: the first handler to run throws, as a faulty config handler in MobiFlight could.
            StartUntilDumpComplete();
            receivedEvents.Clear();
            var hasThrown = false;
            panelUnderTest.OnButtonPressed += (s, e) =>
            {
                if (hasThrown) return;
                hasThrown = true;
                throw new InvalidOperationException("handler bug");
            };

            // Act: a momentary key and a switch change arrive together, so two events are queued.
            Step(500, "K021", "K018");

            // Assert
            Assert.IsTrue(hasThrown);
            Assert.HasCount(2, receivedEvents);
        }

        [TestMethod]
        public void Update_ShouldReleaseTheButton_WhenAnInputHandlerThrewOnThePress()
        {
            // Arrange
            StartUntilDumpComplete();
            receivedEvents.Clear();
            var hasThrown = false;
            panelUnderTest.OnButtonPressed += (s, e) =>
            {
                if (hasThrown) return;
                hasThrown = true;
                throw new InvalidOperationException("handler bug");
            };

            // Act
            Step(500, "K021");
            Step(20);

            // Assert
            Assert.HasCount(2, receivedEvents);
            Assert.AreEqual((double)MobiFlightButton.InputEvent.RELEASE, receivedEvents[1].Value);
        }

        [TestMethod]
        public void Shutdown_ShouldCloseThePortAndNotThrow_WhenDisposingTheTransportFails()
        {
            // Arrange
            StartUntilDumpComplete();
            fakePort.ThrowOnDispose = true;

            // Act
            panelUnderTest.Shutdown();

            // Assert
            Assert.IsFalse(fakePort.IsOpen);
        }

        /// <summary>The shipped EL description plus one value, so the panel can be tested with a store.</summary>
        private static CpFlightDeviceDescription WithNav1Value(CpFlightDeviceDescription device)
        {
            var nav1 = new CpFlightValueInfo(
                "NAV1 ACTIVE", "NAV1 active", [new CpFlightValuePart(string.Empty, 0x0350, 2, CpFlightValueEncoding.Bcd)]);
            return new CpFlightDeviceDescription(device.Model, device.Label, device.Keys, device.Outputs, device.Displays, device.SourceName, null, [nav1]);
        }

        private CpFlightMcp737 CreatePanelWithStore(CpFlightOffsetStore store, CpFlightDeviceDescription device)
        {
            var endpoint = new CpFlightEndpoint { Name = "1", Model = CpFlightMcp737Models.El, Port = "COM5" };
            return new CpFlightMcp737(joystickDefinition, endpoint, fakePort, () => currentTime, device, store);
        }

        [TestMethod]
        public void Update_ShouldKeepTheOffsetValueInTheStore_WhenThePanelReportsADeclaredOffset()
        {
            // Arrange
            var store = new CpFlightOffsetStore();
            panelUnderTest = CreatePanelWithStore(store, WithNav1Value(deviceDescription));
            StartUntilDumpComplete();

            // Act
            Step(100, "E0035025152");

            // Assert
            Assert.IsTrue(store.IsDeclared(0x0350));
            Assert.IsTrue(store.TryRead(0x0350, out var value));
            Assert.AreEqual(5152L, value);
        }

        [TestMethod]
        public void Update_ShouldReportTheOffsetOnce_WhenThePanelReportsAnUndeclaredOffset()
        {
            // Arrange: the shipped EL file declares no values.
            List<string> problems = [];
            var store = new CpFlightOffsetStore(problems.Add);
            panelUnderTest = CreatePanelWithStore(store, deviceDescription);
            StartUntilDumpComplete();

            // Act
            Step(100, "E0035025152");
            Step(100, "E0035025153");

            // Assert
            Assert.HasCount(1, problems);
            Assert.IsFalse(store.TryRead(0x0350, out _));
        }

        [TestMethod]
        public void Update_ShouldShareTheStoreBetweenPanels_WhenTwoPanelsDeclareTheSameOffset()
        {
            // Arrange
            List<string> problems = [];
            var store = new CpFlightOffsetStore(problems.Add);
            var otherPort = new FakePort();
            var otherEndpoint = new CpFlightEndpoint { Name = "2", Model = CpFlightMcp737Models.El, Port = "COM6" };
            _ = new CpFlightMcp737(joystickDefinition, otherEndpoint, otherPort, () => currentTime, WithNav1Value(deviceDescription), store);

            // Act
            panelUnderTest = CreatePanelWithStore(store, WithNav1Value(deviceDescription));

            // Assert: identical declarations are harmless.
            Assert.IsEmpty(problems);
            Assert.IsTrue(store.IsDeclared(0x0350));
        }

        [TestMethod]
        public void Update_ShouldRaiseNoEvent_WhenAValueIsForADisplayThisPanelDoesNotHave()
        {
            // Arrange: a chained EFIS reports its knobs as V12 and V13, which the MCP does not have.
            StartUntilDumpComplete();
            receivedEvents.Clear();

            // Act
            Step(500, "V12 250");

            // Assert
            Assert.IsEmpty(receivedEvents);
        }

        #endregion

        #region Capture

        /// <summary>A panel whose fake port is wrapped by a capture writer that writes into a folder of its own.</summary>
        private CpFlightMcp737 PanelWithCapture(string folder, out CpFlightCaptureWriter writer)
        {
            writer = new CpFlightCaptureWriter(folder, () => currentTime);
            Assert.IsTrue(writer.Open(CpFlightMcp737Models.El, "serial, 38400 baud", "test"));
            var endpoint = new CpFlightEndpoint { Name = "7", Model = CpFlightMcp737Models.El, Port = "COM5", CaptureTraffic = true };
            return new CpFlightMcp737(
                joystickDefinition, endpoint, CpFlightCapturingTransport.Wrap(new FakePort(), writer), () => currentTime, deviceDescription);
        }

        [TestMethod]
        public void Checklist_ShouldCoverEveryControlOfTheShippedElFile_WhenBuilt()
        {
            // Arrange
            // Act
            var steps = CpFlightCaptureChecklist.Build(deviceDescription);

            // Assert: 18 momentary keys, 4 switches (two keys each) and 6 windows, in that order.
            Assert.HasCount(28, steps);
            Assert.AreEqual(18, steps.Count(step => step.Kind == CpFlightChecklistStepKind.Button));
            Assert.AreEqual(4, steps.Count(step => step.Kind == CpFlightChecklistStepKind.Switch));
            Assert.AreEqual(6, steps.Count(step => step.Kind == CpFlightChecklistStepKind.Knob));
            Assert.AreEqual("SPD INTV", steps[0].Label);
            CollectionAssert.AreEqual(
                new[] { "FD F/O", "A/T ARM", "FD CAPT", "A/P DISENGAGE" },
                steps.Where(step => step.Kind == CpFlightChecklistStepKind.Switch).Select(step => step.Label).ToArray());
        }

        [TestMethod]
        public void GetCaptureState_ShouldBeNull_WhenThePanelIsNotCaptured()
        {
            // Act and assert: the panel made in Setup has a plain transport.
            Assert.IsNull(panelUnderTest.GetCaptureState());
        }

        [TestMethod]
        public void AddCaptureMark_ShouldReturnFalse_WhenThePanelIsNotCaptured()
        {
            // Act and assert
            Assert.IsFalse(panelUnderTest.AddCaptureMark("note"));
        }

        [TestMethod]
        public void GetCaptureState_ShouldReportTheFileNameWithoutItsFolder_WhenThePanelIsCaptured()
        {
            // Arrange
            var folder = Path.Combine(Path.GetTempPath(), "cpflight-capture-test-" + Guid.NewGuid().ToString("N"));
            CpFlightCaptureWriter writer = null;
            try
            {
                var capturedPanel = PanelWithCapture(folder, out writer);

                // Act
                var state = capturedPanel.GetCaptureState();

                // Assert: model and name identify the panel; the file name carries no folder, which can hold a user name.
                Assert.IsNotNull(state);
                Assert.AreEqual(CpFlightMcp737Models.El, state.Model);
                Assert.AreEqual("7", state.Name);
                Assert.IsTrue(state.IsActive);
                Assert.AreEqual(Path.GetFileName(writer.FilePath), state.FileName);
                Assert.DoesNotContain(Path.DirectorySeparatorChar.ToString(), state.FileName);
            }
            finally
            {
                // The writer holds its file open, so it is closed before the folder goes.
                writer?.Dispose();
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
        }

        [TestMethod]
        public void AddCaptureMark_ShouldWriteAMarkLine_WhenThePanelIsCaptured()
        {
            // Arrange
            var folder = Path.Combine(Path.GetTempPath(), "cpflight-capture-test-" + Guid.NewGuid().ToString("N"));
            CpFlightCaptureWriter writer = null;
            try
            {
                var capturedPanel = PanelWithCapture(folder, out writer);

                // Act
                var added = capturedPanel.AddCaptureMark("turned the NAV1 standby knob right three clicks");

                // Assert
                Assert.IsTrue(added);
                // The writer still holds the file open, so it is read with sharing allowed.
                string text;
                using (var stream = new FileStream(writer.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream))
                {
                    text = reader.ReadToEnd();
                }
                StringAssert.Contains(text, "MARK");
                StringAssert.Contains(text, "turned the NAV1 standby knob right three clicks");
            }
            finally
            {
                // The writer holds its file open, so it is closed before the folder goes.
                writer?.Dispose();
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
        }

        #endregion

        #region Reset panel and output test

        [TestMethod]
        public void ResetPanel_ShouldSendK999AndCloseThePort_WhenThePanelIsReady()
        {
            // Arrange
            StartUntilDumpComplete();

            // Act
            panelUnderTest.ResetPanel();

            // Assert
            Assert.AreEqual("K999\\0", fakePort.Written[^1]);
            Assert.IsFalse(fakePort.IsOpen);
        }

        [TestMethod]
        public void ResetPanel_ShouldStartTheSessionAgainAfterAShortPause_WhenThePanelWasReady()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.ResetPanel();
            int opensBefore = fakePort.OpenCount;

            // Act
            Step(100);
            int opensAfterShortWait = fakePort.OpenCount;
            Step(600);

            // Assert: not at once, so the port is released first, then a normal start with Q001.
            Assert.AreEqual(opensBefore, opensAfterShortWait);
            Assert.AreEqual(opensBefore + 1, fakePort.OpenCount);
            Assert.IsTrue(fakePort.IsOpen);
            Assert.AreEqual("Q001\\0", fakePort.Written[^1]);
        }

        [TestMethod]
        public void ResetPanel_ShouldSendTheLedsTheConfigWantsAgain_WhenThePanelIsReadyAgain()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetOutputDeviceState("N1", 1);
            panelUnderTest.UpdateOutputDeviceStates();
            int sentBefore = fakePort.Written.Count(w => w == "L0121");
            panelUnderTest.ResetPanel();
            Step(600);

            // Act: the panel answers the new session the way it did the first time.
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
            Step(1960, "K038", "K041");
            Step(32, "K020", "K017", "V06 359");
            Step(600);

            // Assert: after the K999 the config's LED state is sent again (once, plus the usual 300 ms verify resend).
            Assert.AreEqual(1, sentBefore);
            int resetIndex = fakePort.Written.IndexOf("K999\\0");
            Assert.IsGreaterThan(-1, resetIndex, string.Join(",", fakePort.Written));
            Assert.IsTrue(
                fakePort.Written.Skip(resetIndex).Contains("L0121"),
                string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void ResetPanel_ShouldNotThrow_WhenThePanelNeverStarted()
        {
            // Arrange
            // Act
            panelUnderTest.ResetPanel();

            // Assert
            Assert.IsEmpty(fakePort.Written);
        }

        [TestMethod]
        public void SetTestOutput_ShouldSendTheLedAtOnce_WhenThePanelIsReady()
        {
            // Arrange
            StartUntilDumpComplete();

            // Act
            var result = panelUnderTest.SetTestOutput("N1", true);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.Ok, result);
            CollectionAssert.Contains(fakePort.Written, "L0121");
        }

        [TestMethod]
        public void SetTestOutput_ShouldReturnNotReady_WhenThePanelHasNotFinishedStarting()
        {
            // Arrange
            panelUnderTest.Connect(IntPtr.Zero);

            // Act
            var result = panelUnderTest.SetTestOutput("N1", true);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.NotReady, result);
            CollectionAssert.DoesNotContain(fakePort.Written, "L0121");
        }

        [TestMethod]
        [DataRow("LAMP TEST")]
        [DataRow("BACKLIGHT")]
        [DataRow("BATTERY")]
        [DataRow("SPEED WINDOW")]
        [DataRow("NO SUCH OUTPUT")]
        public void SetTestOutput_ShouldReturnNotAllowedAndSendNothing_WhenTheOutputIsNotAPlainLed(string outputId)
        {
            // Arrange
            StartUntilDumpComplete();
            int writtenBefore = fakePort.Written.Count;

            // Act
            var result = panelUnderTest.SetTestOutput(outputId, true);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.NotAllowed, result);
            Assert.AreEqual(writtenBefore, fakePort.Written.Count);
        }

        [TestMethod]
        public void EndOutputTest_ShouldSwitchTheTestLedOff_WhenTheConfigWantedNothing()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetTestOutput("N1", true);

            // Act
            panelUnderTest.EndOutputTest();

            // Assert
            CollectionAssert.Contains(fakePort.Written, "L1121");
        }

        [TestMethod]
        public void EndOutputTest_ShouldPutBackWhatTheConfigWanted_WhenTheTestSwitchedThatLedOff()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetOutputDeviceState("N1", 1);
            panelUnderTest.UpdateOutputDeviceStates();
            panelUnderTest.SetTestOutput("N1", false);
            int onBefore = fakePort.Written.Count(w => w == "L0121");

            // Act
            panelUnderTest.EndOutputTest();

            // Assert: the config's lit LED is lit again.
            Assert.AreEqual(onBefore + 1, fakePort.Written.Count(w => w == "L0121"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void EndOutputTest_ShouldSendNothing_WhenNoTestWasStarted()
        {
            // Arrange
            StartUntilDumpComplete();
            int writtenBefore = fakePort.Written.Count;

            // Act
            panelUnderTest.EndOutputTest();

            // Assert
            Assert.AreEqual(writtenBefore, fakePort.Written.Count);
        }

        [TestMethod]
        public void ResetPanel_ShouldForgetTheTest_WhenTheTestLedWasOn()
        {
            // Arrange
            StartUntilDumpComplete();
            panelUnderTest.SetTestOutput("N1", true);
            panelUnderTest.ResetPanel();
            Step(600);

            // Act
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
            Step(1960, "K038", "K041");
            Step(32, "K020", "K017", "V06 359");
            Step(600);

            // Assert: the test LED stays off after the reset; only the first (test) command was ever sent.
            Assert.AreEqual(1, fakePort.Written.Count(w => w == "L0121"), string.Join(",", fakePort.Written));
        }

        #endregion

        #region Output test: display windows

        // The writes to one window in the order they were sent, with a repeat of the same command counted once
        // (the output test sends every window write twice, 300 ms apart).
        private List<string> WindowWrites(string prefix)
        {
            var writes = new List<string>();
            foreach (var written in fakePort.Written.Where(w => w.StartsWith(prefix)))
            {
                if (writes.Count == 0 || writes[^1] != written) writes.Add(written);
            }

            return writes;
        }

        [TestMethod]
        public void SetTestOutput_ShouldShowTheValueAtOnce_WhenAWindowTestValueIsGiven()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);

            // Act
            var result = panelUnderTest.SetTestOutput("LCD HEADING", true, "188");

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.Ok, result);
            CollectionAssert.Contains(fakePort.Written, "V03 188");
        }

        [TestMethod]
        public void SetTestOutput_ShouldSendTheValueAgainAfterAShortWhile_WhenAWindowTestValueIsGiven()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestOutput("LCD HEADING", true, "188");

            // Act
            Step(100);
            int afterTheFirst = fakePort.Written.Count(w => w == "V03 188");
            Step(300);

            // Assert: the panel can miss a command, so the value is written a second time, and no more than twice.
            Assert.AreEqual(1, afterTheFirst);
            Assert.AreEqual(2, fakePort.Written.Count(w => w == "V03 188"));
            Step(1000);
            Assert.AreEqual(2, fakePort.Written.Count(w => w == "V03 188"));
        }

        [TestMethod]
        public void SetTestOutput_ShouldWaitForThePanelToSettle_WhenALedWasSentJustBefore()
        {
            // Arrange: a LED command goes out, then the first window value is asked for at once.
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestOutput("MA FD CAPT", true);

            // Act
            panelUnderTest.SetTestOutput("LCD HEADING", true, "188");
            int rightAfter = fakePort.Written.Count(w => w == "V03 188");
            Step(350);

            // Assert: the value follows the LED command by about 300 ms, not in the same instant.
            Assert.AreEqual(0, rightAfter);
            Assert.AreEqual(1, fakePort.Written.Count(w => w == "V03 188"));
        }

        [TestMethod]
        [DataRow("LCD HEADING", "200")]
        [DataRow("LCD NOT THERE", "188")]
        public void SetTestOutput_ShouldReturnNotAllowedAndSendNothing_WhenTheWindowValueIsNotATestValue(string displayId, string value)
        {
            // Arrange
            StartUntilDumpComplete();
            int writtenBefore = fakePort.Written.Count;

            // Act
            var result = panelUnderTest.SetTestOutput(displayId, true, value);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.NotAllowed, result);
            Assert.AreEqual(writtenBefore, fakePort.Written.Count);
        }

        [TestMethod]
        public void SetTestOutput_ShouldReturnNotReady_WhenAWindowValueIsGivenBeforeTheStartIsDone()
        {
            // Arrange
            panelUnderTest.Connect(IntPtr.Zero);

            // Act
            var result = panelUnderTest.SetTestOutput("LCD HEADING", true, "188");

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.NotReady, result);
        }

        // Lets the fake clock run in steps of 300 ms, which is how far apart the queued test commands go out (one per
        // update).
        private void StepThroughTheQueue(int steps)
        {
            for (int step = 0; step < steps; step++)
            {
                Step(300);
            }
        }

        // The commands of a list, in the order they were sent, taken out of everything else that was written.
        private List<string> WrittenOf(params string[] commands) => fakePort.Written.Where(written => commands.Contains(written)).ToList();

        [TestMethod]
        public void SetTestOutput_ShouldSetTheBeforeTestOutputsInTheOrderOfTheFileAndThenWriteTheValue_WhenTheWindowNeedsThem()
        {
            // Arrange: the V/S window stays blank until its output is on; the file also lights the V/S LED.
            StartUntilDumpComplete();
            Step(400);

            // Act
            panelUnderTest.SetTestOutput("LCD VERTICAL SPEED", true, "1800");
            var rightAfter = fakePort.Written.ToList();
            StepThroughTheQueue(5);

            // Assert: window on, LED on, then the value; each one twice, 300 ms apart (the panel can miss one).
            CollectionAssert.Contains(rightAfter, "X1105");
            CollectionAssert.DoesNotContain(rightAfter, "V05+1800");
            CollectionAssert.AreEqual(
                new[] { "X1105", "X1105", "L0131", "L0131", "V05+1800", "V05+1800" },
                WrittenOf("X1105", "L0131", "V05+1800"));
        }

        [TestMethod]
        public void SetTestOutput_ShouldSetTheBeforeTestOutputsOnlyOnce_WhenTheWindowShowsTwoValues()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestOutput("LCD VERTICAL SPEED", true, "1800");
            StepThroughTheQueue(5);

            // Act
            panelUnderTest.SetTestOutput("LCD VERTICAL SPEED", true, "-5800");
            StepThroughTheQueue(3);

            // Assert: the window is already on, so only the second value is written (twice).
            Assert.AreEqual(2, fakePort.Written.Count(w => w == "X1105"));
            Assert.AreEqual(2, fakePort.Written.Count(w => w == "L0131"));
            CollectionAssert.AreEqual(new[] { "V05+1800", "V05-5800" }, WindowWrites("V05"));
        }

        [TestMethod]
        public void SetTestOutput_ShouldSetTheAfterTestOutputsOfTheLastWindow_WhenAnotherWindowIsTested()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestOutput("LCD VERTICAL SPEED", true, "-5800");
            StepThroughTheQueue(5);

            // Act
            panelUnderTest.SetTestOutput("LCD COURSE FO", true, "188");
            StepThroughTheQueue(5);

            // Assert: the V/S LED and the V/S window go off, in the order of the file, before the next window's value.
            CollectionAssert.AreEqual(new[] { "L1131", "L1131", "X1005", "X1005" }, WrittenOf("L1131", "X1005"));
            Assert.IsLessThan(fakePort.Written.IndexOf("V06 188"), fakePort.Written.LastIndexOf("X1005"));
        }

        [TestMethod]
        public void EndOutputTest_ShouldSetTheAfterTestOutputsOfTheWindowThatWasTested_WhenTheTestShowedAWindowValue()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestOutput("LCD VERTICAL SPEED", true, "1800");
            StepThroughTheQueue(6);

            // Act
            panelUnderTest.EndOutputTest();
            StepThroughTheQueue(4);

            // Assert: the window and its LED go off again, and the value is not written to the window a second time.
            CollectionAssert.AreEqual(new[] { "L1131", "L1131", "X1005", "X1005" }, WrittenOf("L1131", "X1005"));
            CollectionAssert.AreEqual(new[] { "V05+1800" }, WindowWrites("V05"));
        }

        [TestMethod]
        public void EndOutputTest_ShouldLeaveAWindowWithoutAnAfterTestListAsItIs_WhenTheTestShowedAValueInIt()
        {
            // Arrange: the speed window has a BeforeTest output and no AfterTest list.
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestOutput("LCD SPEED", true, "188");
            StepThroughTheQueue(5);
            int writtenBefore = fakePort.Written.Count;

            // Act
            panelUnderTest.EndOutputTest();
            StepThroughTheQueue(3);

            // Assert: nothing is sent, in particular no blank for the speed window.
            Assert.AreEqual(writtenBefore, fakePort.Written.Count, string.Join(",", fakePort.Written));
            CollectionAssert.DoesNotContain(fakePort.Written, "X1002");
        }

        [TestMethod]
        [DataRow("V/S WINDOW", true, "X1105")]
        [DataRow("V/S WINDOW", false, "X1005")]
        [DataRow("SPEED WINDOW", true, "X1102")]
        [DataRow("SPEED WINDOW", false, "X1002")]
        [DataRow("V/S", true, "L0131")]
        [DataRow("V/S", false, "L1131")]
        public void SetTestOutput_ShouldSendTheOutputAtOnce_WhenAWindowNamesItAndItIsLeftAsIs(string outputId, bool on, string expectedCommand)
        {
            // Arrange: a capture turns the window on before the owner turns its knob.
            StartUntilDumpComplete();
            Step(400);

            // Act
            var result = panelUnderTest.SetTestOutput(outputId, on, leaveAsIs: true);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.Ok, result);
            CollectionAssert.Contains(fakePort.Written, expectedCommand);
        }

        [TestMethod]
        [DataRow("N1")]
        [DataRow("LAMP TEST")]
        [DataRow("BATTERY")]
        [DataRow("LCD HEADING")]
        [DataRow("NO SUCH OUTPUT")]
        public void SetTestOutput_ShouldReturnNotAllowedAndSendNothing_WhenNoWindowNamesTheOutputAndItIsLeftAsIs(string outputId)
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            int writtenBefore = fakePort.Written.Count;

            // Act
            var result = panelUnderTest.SetTestOutput(outputId, true, leaveAsIs: true);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.NotAllowed, result);
            Assert.AreEqual(writtenBefore, fakePort.Written.Count);
        }

        [TestMethod]
        public void SetTestOutput_ShouldNotSwitchTheOutputBackOn_WhenThePanelIsResetAfterwards()
        {
            // Arrange: the output is not something the config wants, so a new session does not send it again.
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestOutput("V/S WINDOW", true, leaveAsIs: true);
            StepThroughTheQueue(2);
            int sentBefore = fakePort.Written.Count(w => w == "X1105");
            panelUnderTest.ResetPanel();
            Step(600);

            // Act
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
            Step(1960, "K038", "K041");
            Step(32, "K020", "K017", "V06 359");
            Step(600);

            // Assert
            Assert.AreEqual(sentBefore, fakePort.Written.Count(w => w == "X1105"), string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void EndOutputTest_ShouldLeaveTheOutputAsItIs_WhenACaptureSwitchedItOn()
        {
            // Arrange: only the switches of the capture card were used, no window was prepared.
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestOutput("V/S WINDOW", true, leaveAsIs: true);
            StepThroughTheQueue(2);
            int sentBefore = fakePort.Written.Count;

            // Act
            panelUnderTest.EndOutputTest();
            StepThroughTheQueue(3);

            // Assert: nothing is sent, in particular no X1005 that would blank the window.
            Assert.AreEqual(sentBefore, fakePort.Written.Count, string.Join(",", fakePort.Written));
        }

        [TestMethod]
        public void SetTestOutput_ShouldReturnNotReady_WhenAnOutputIsSwitchedBeforeTheStartIsDone()
        {
            // Arrange: the panel has not answered yet.
            panelUnderTest.Connect(IntPtr.Zero);

            // Act
            var result = panelUnderTest.SetTestOutput("V/S WINDOW", true, leaveAsIs: true);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.NotReady, result);
            CollectionAssert.DoesNotContain(fakePort.Written, "X1105");
        }

        #region Capture step: prepare and clear a window

        [TestMethod]
        public void SetTestWindow_ShouldSetTheBeforeTestOutputsAndWriteTheStartValue_WhenAKnobStepStarts()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);

            // Act
            var result = panelUnderTest.SetTestWindow("LCD VERTICAL SPEED", prepare: true);
            StepThroughTheQueue(5);

            // Assert: window on, LED on, start value, each twice.
            Assert.AreEqual(CpFlightTestOutputResult.Ok, result);
            CollectionAssert.AreEqual(
                new[] { "X1105", "X1105", "L0131", "L0131", "V05+1800", "V05+1800" },
                WrittenOf("X1105", "L0131", "V05+1800"));
        }

        [TestMethod]
        public void SetTestWindow_ShouldSetTheAfterTestOutputs_WhenTheKnobStepEnds()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestWindow("LCD VERTICAL SPEED", prepare: true);
            StepThroughTheQueue(6);

            // Act
            var result = panelUnderTest.SetTestWindow("LCD VERTICAL SPEED", prepare: false);
            StepThroughTheQueue(4);

            // Assert: LED off, then the window off, each twice.
            Assert.AreEqual(CpFlightTestOutputResult.Ok, result);
            CollectionAssert.AreEqual(new[] { "L1131", "L1131", "X1005", "X1005" }, WrittenOf("L1131", "X1005"));
        }

        [TestMethod]
        public void SetTestWindow_ShouldSetTheAfterTestOutputsOfTheEarlierWindow_WhenTheNextKnobStepStarts()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestWindow("LCD VERTICAL SPEED", prepare: true);
            StepThroughTheQueue(6);

            // Act
            panelUnderTest.SetTestWindow("LCD SPEED", prepare: true);
            StepThroughTheQueue(6);

            // Assert: the V/S window is cleared before the speed window is switched on.
            Assert.IsLessThan(fakePort.Written.IndexOf("X1102"), fakePort.Written.LastIndexOf("X1005"));
        }

        [TestMethod]
        public void SetTestWindow_ShouldSendNothing_WhenTheWindowWasNeverPrepared()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            int writtenBefore = fakePort.Written.Count;

            // Act
            var result = panelUnderTest.SetTestWindow("LCD VERTICAL SPEED", prepare: false);
            StepThroughTheQueue(3);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.Ok, result);
            Assert.AreEqual(writtenBefore, fakePort.Written.Count);
        }

        [TestMethod]
        public void SetTestWindow_ShouldSendNothing_WhenTheWindowHasNoBeforeTestAndNoStartValue()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            int writtenBefore = fakePort.Written.Count;

            // Act
            var result = panelUnderTest.SetTestWindow("LCD HEADING", prepare: true);
            StepThroughTheQueue(3);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.Ok, result);
            Assert.AreEqual(writtenBefore, fakePort.Written.Count);
        }

        [TestMethod]
        public void SetTestWindow_ShouldReturnNotAllowed_WhenTheDisplayIsUnknown()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);

            // Act
            var result = panelUnderTest.SetTestWindow("LCD NOT THERE", prepare: true);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.NotAllowed, result);
        }

        [TestMethod]
        public void SetTestWindow_ShouldReturnNotReady_WhenThePanelHasNotFinishedStarting()
        {
            // Arrange
            panelUnderTest.Connect(IntPtr.Zero);

            // Act
            var result = panelUnderTest.SetTestWindow("LCD VERTICAL SPEED", prepare: true);

            // Assert
            Assert.AreEqual(CpFlightTestOutputResult.NotReady, result);
        }

        [TestMethod]
        public void ResetPanel_ShouldNotSetTheAfterTestOutputs_WhenAWindowIsPrepared()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestWindow("LCD VERTICAL SPEED", prepare: true);
            StepThroughTheQueue(6);

            // Act
            panelUnderTest.ResetPanel();
            Step(600);

            // Assert: the panel returns to its firmware defaults on the reset, so nothing is sent to blank the window.
            CollectionAssert.DoesNotContain(fakePort.Written, "X1005");
            CollectionAssert.DoesNotContain(fakePort.Written, "L1131");
        }

        #endregion

        [TestMethod]
        public void ResetPanel_ShouldEndTheSessionWithoutWritingToTheWindow_WhenAWindowTestIsRunning()
        {
            // Arrange
            StartUntilDumpComplete();
            Step(10, "V06 359");
            Step(400);
            panelUnderTest.SetTestOutput("LCD COURSE FO", true, "188");

            // Act
            panelUnderTest.ResetPanel();

            // Assert: the panel returns to its firmware defaults on the reset; nothing is put back before it.
            Assert.AreEqual("K999\\0", fakePort.Written[^1]);
            CollectionAssert.AreEqual(new[] { "V06 188" }, WindowWrites("V06"));
        }

        [TestMethod]
        public void ResetPanel_ShouldNotSendTheTestValueAgain_WhenTheRepeatWasStillWaiting()
        {
            // Arrange: the value was sent once and its repeat is still queued when the reset comes.
            StartUntilDumpComplete();
            Step(400);
            panelUnderTest.SetTestOutput("LCD HEADING", true, "188");
            panelUnderTest.ResetPanel();
            Step(600);

            // Act: the new session starts and the panel is ready again.
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
            Step(1960, "K038", "K041");
            Step(32, "K020", "K017", "V06 359");
            Step(600);

            // Assert
            Assert.AreEqual(1, fakePort.Written.Count(w => w == "V03 188"));
        }

        [TestMethod]
        public void ResetPanel_ShouldWriteTheConfigValueAgain_WhenAKnobHadBeenTurnedToTheSameValue()
        {
            // Arrange: the config wants 090 and the knob was turned to 090, so the window is not written again. A reset
            // puts the panel back on its firmware default, which no longer shows 090.
            StartUntilDumpComplete();
            panelUnderTest.SetLcdDisplay("LCD HEADING", "90");
            panelUnderTest.UpdateOutputDeviceStates();
            Step(500, "V03 090");
            Step(600);
            int writesBeforeTheReset = fakePort.Written.Count(w => w == "V03 090");
            panelUnderTest.ResetPanel();
            Step(600);

            // Act
            Step(35, "KCPF");
            Step(15, "CPMCP737EL116");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485");
            Step(1960, "K038", "K041");
            Step(32, "K020", "K017", "V06 359");
            Step(600);

            // Assert: the value is written again on the new session.
            Assert.AreEqual(writesBeforeTheReset + 1, fakePort.Written.Count(w => w == "V03 090"), string.Join(",", fakePort.Written));
        }

        #endregion
    }
}
