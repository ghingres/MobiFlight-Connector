using Microsoft.VisualStudio.TestTools.UnitTesting;
using MobiFlight;
using MobiFlight.BrowserMessages;
using MobiFlight.BrowserMessages.Incoming;
using MobiFlight.BrowserMessages.Incoming.Handler;
using MobiFlight.BrowserMessages.Outgoing;
using MobiFlight.FSUIPC;
using MobiFlight.Joysticks.CpFlight;
using MobiFlight.ProSim;
using MobiFlight.SimConnectMSFS;
using MobiFlight.xplane;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using MobiFlightProperties = MobiFlight.Properties;

namespace MobiFlightUnitTests.MobiFlight.BrowserMessages.Incoming.Handler
{
    [TestClass]
    public class CpFlightSettingsHandlerTests
    {
        private Mock<ExecutionManager> mockExecutionManager;
        private CpFlightSettingsHandler handler;
        private List<CpFlightSettingsUpdate> publishedUpdates;

        // The user settings are shared by all tests, so every test restores what it found.
        private string originalEndpoints;
        private bool originalAutoDetect;

        /// <summary>A device description with no keys, outputs or displays: the handler only needs the model and its connections.</summary>
        private static CpFlightDeviceDescription ModelOnly(string model, params CpFlightEndpointType[] connections)
            => new(model, model + " panel", [], [], [], connections: connections);

        [TestInitialize]
        public void Setup()
        {
            // The handler offers the models the catalog knows; the tests do not read the device files from disk.
            CpFlightDeviceCatalog.Use(
            [
                ModelOnly("MCP737EL", CpFlightEndpointType.Serial),
                ModelOnly("MCP737NG", CpFlightEndpointType.Serial),
                ModelOnly("MCP737PRO", CpFlightEndpointType.Serial, CpFlightEndpointType.Tcp),
            ]);

            // The family catalogue lists the EL and the PRO; the NG is left out on purpose, to test a model without a family.
            CpFlightFamilyCatalog.Use(
            [
                new CpFlightFamilyInfo("MCP", "Mode control panel (MCP)", CpFlightFamilyInfo.McpAsciiProtocol,
                [
                    new CpFlightFamilyModel("MCP737EL"),
                    new CpFlightFamilyModel("MCP737PRO", 38400, new CpFlightTcpDefaults("192.168.1.40", 4500)),
                ]),
            ]);

            originalEndpoints = MobiFlightProperties.Settings.Default.CpFlightEndpoints;
            originalAutoDetect = MobiFlightProperties.Settings.Default.CpFlightAutoDetect;
            MobiFlightProperties.Settings.Default.CpFlightEndpoints = "[]";
            MobiFlightProperties.Settings.Default.CpFlightAutoDetect = false;

            mockExecutionManager = new Mock<ExecutionManager>(
                IntPtr.Zero,
                new Mock<XplaneCacheInterface>().Object,
                new Mock<SimConnectCacheInterface>().Object,
                new Mock<FSUIPCCacheInterface>().Object,
                new Mock<ProSimCacheInterface>().Object);

            publishedUpdates = [];
            List<CpFlightPortOption> fakePorts =
            [
                new CpFlightPortOption { PortName = "COM5", IsCandidate = true },
                new CpFlightPortOption { PortName = "COM1", IsCandidate = false },
            ];
            handler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                update => publishedUpdates.Add(update),
                () => fakePorts);
        }

        [TestCleanup]
        public void Cleanup()
        {
            MobiFlightProperties.Settings.Default.CpFlightEndpoints = originalEndpoints;
            MobiFlightProperties.Settings.Default.CpFlightAutoDetect = originalAutoDetect;
            MobiFlightProperties.Settings.Default.Save();
            CpFlightDeviceCatalog.Reload();
            CpFlightFamilyCatalog.Reload();

            // Stale ExecutionManager subscribers on the singleton would otherwise leak into other test classes
            MessageExchange.Instance.ClearSubscriptions();
        }

        #region Request

        [TestMethod]
        public void Handle_ShouldPublishStoredSettingsAndPorts_WhenSettingsAreRequested()
        {
            // Arrange
            MobiFlightProperties.Settings.Default.CpFlightEndpoints =
                CpFlightEndpointList.Serialize([new CpFlightEndpoint { Name = "1", Port = "COM5" }]);
            MobiFlightProperties.Settings.Default.CpFlightAutoDetect = true;

            // Act
            handler.Handle(new CommandRequestCpFlightSettings());

            // Assert
            Assert.HasCount(1, publishedUpdates);
            var update = publishedUpdates[0];
            Assert.HasCount(1, update.Endpoints);
            Assert.AreEqual("COM5", update.Endpoints[0].Port);
            Assert.IsTrue(update.AutoDetect);
            Assert.HasCount(2, update.Ports);
            Assert.AreEqual("COM5", update.Ports[0].PortName);
            Assert.IsEmpty(update.Problems);
            CollectionAssert.AreEqual(new[] { "MCP737EL", "MCP737NG", "MCP737PRO" }, update.Models.Select(m => m.Model).ToArray());
            Assert.AreEqual(CpFlightEndpoint.DefaultTcpPort, update.DefaultTcpPort);
            Assert.AreEqual(5, update.DefaultConnectTimeoutSeconds);
        }

        [TestMethod]
        public void Handle_ShouldOfferTcpOnlyForThePro_WhenSettingsAreRequested()
        {
            // Arrange
            // Act
            handler.Handle(new CommandRequestCpFlightSettings());

            // Assert
            var models = publishedUpdates[0].Models.ToDictionary(m => m.Model);
            CollectionAssert.AreEqual(new[] { CpFlightEndpointType.Serial }, models["MCP737EL"].Connections);
            CollectionAssert.AreEqual(new[] { CpFlightEndpointType.Serial }, models["MCP737NG"].Connections);
            CollectionAssert.AreEqual(new[] { CpFlightEndpointType.Serial, CpFlightEndpointType.Tcp }, models["MCP737PRO"].Connections);
        }

        [TestMethod]
        public void Handle_ShouldCarryTheFamilyAndTcpDefaults_WhenTheCatalogListsTheModel()
        {
            // Arrange
            // Act
            handler.Handle(new CommandRequestCpFlightSettings());

            // Assert
            var models = publishedUpdates[0].Models.ToDictionary(m => m.Model);
            Assert.AreEqual("MCP", models["MCP737PRO"].Family);
            Assert.AreEqual("Mode control panel (MCP)", models["MCP737PRO"].FamilyLabel);
            Assert.AreEqual("192.168.1.40", models["MCP737PRO"].DefaultHost);
            Assert.AreEqual(4500, models["MCP737PRO"].DefaultTcpPort);
        }

        [TestMethod]
        public void Handle_ShouldStartWithTheGeneralTcpPortAndNoHost_WhenTheCatalogGivesNoTcpDefaults()
        {
            // Arrange
            // Act
            handler.Handle(new CommandRequestCpFlightSettings());

            // Assert
            var models = publishedUpdates[0].Models.ToDictionary(m => m.Model);
            Assert.AreEqual("MCP", models["MCP737EL"].Family);
            Assert.AreEqual(string.Empty, models["MCP737EL"].DefaultHost);
            Assert.AreEqual(CpFlightEndpoint.DefaultTcpPort, models["MCP737EL"].DefaultTcpPort);
        }

        [TestMethod]
        public void Handle_ShouldOfferTheModelWithoutAFamily_WhenTheCatalogDoesNotListIt()
        {
            // Arrange
            // Act
            handler.Handle(new CommandRequestCpFlightSettings());

            // Assert: a user's own device file still works; it just has no family to sit in.
            var ng = publishedUpdates[0].Models.Single(m => m.Model == "MCP737NG");
            Assert.AreEqual(string.Empty, ng.Family);
            Assert.AreEqual(string.Empty, ng.FamilyLabel);
        }

        #endregion

        #region Clear values

        [TestMethod]
        public void Handle_ShouldClearTheValuesAndTouchNothingElse_WhenClearIsRequested()
        {
            // Arrange
            var clearCount = 0;
            var clearingHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, update => publishedUpdates.Add(update), () => [], () => clearCount++);

            // Act
            clearingHandler.Handle(new CommandClearCpFlightValues());

            // Assert: no restart and no new settings message; only the values are forgotten.
            Assert.AreEqual(1, clearCount);
            Assert.IsEmpty(publishedUpdates);
            mockExecutionManager.Verify(manager => manager.RestartJoystickManager(), Times.Never);
        }

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenClearingTheValuesFails()
        {
            // Arrange
            var failingHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, update => publishedUpdates.Add(update), () => [],
                () => throw new InvalidOperationException("store bug"));

            // Act
            failingHandler.Handle(new CommandClearCpFlightValues());

            // Assert
            Assert.IsEmpty(publishedUpdates);
        }

        #endregion

        #region Update

        [TestMethod]
        public void Handle_ShouldStoreEndpointsAndRestartJoystickManager_WhenListIsValid()
        {
            // Arrange
            var command = new CommandUpdateCpFlightSettings
            {
                Endpoints =
                [
                    new CpFlightEndpoint { Name = "1", Port = "COM5" },
                    new CpFlightEndpoint { Name = "2", Model = "MCP737PRO", Type = CpFlightEndpointType.Tcp, Host = "192.168.1.40", TcpPort = 4500 },
                ],
                AutoDetect = true,
            };

            // Act
            handler.Handle(command);

            // Assert
            var stored = CpFlightEndpointList.Parse(MobiFlightProperties.Settings.Default.CpFlightEndpoints);
            Assert.HasCount(2, stored);
            Assert.AreEqual("192.168.1.40", stored[1].Host);
            Assert.IsTrue(MobiFlightProperties.Settings.Default.CpFlightAutoDetect);
            mockExecutionManager.Verify(m => m.RestartJoystickManager(), Times.Once);
        }

        [TestMethod]
        public void Handle_ShouldPublishStoredSettingsWithoutProblems_WhenListIsValid()
        {
            // Arrange
            var command = new CommandUpdateCpFlightSettings
            {
                Endpoints = [new CpFlightEndpoint { Name = "1", Port = "COM5" }],
                AutoDetect = false,
            };

            // Act
            handler.Handle(command);

            // Assert
            Assert.HasCount(1, publishedUpdates);
            Assert.IsEmpty(publishedUpdates[0].Problems);
            Assert.HasCount(1, publishedUpdates[0].Endpoints);
        }

        [TestMethod]
        public void Handle_ShouldKeepStoredSettingsAndReportProblems_WhenListIsInvalid()
        {
            // Arrange
            MobiFlightProperties.Settings.Default.CpFlightEndpoints =
                CpFlightEndpointList.Serialize([new CpFlightEndpoint { Name = "1", Port = "COM5" }]);
            var command = new CommandUpdateCpFlightSettings
            {
                Endpoints =
                [
                    new CpFlightEndpoint { Name = "1", Port = "COM7" },
                    new CpFlightEndpoint { Name = "1", Port = "COM7" },
                ],
                AutoDetect = true,
            };

            // Act
            handler.Handle(command);

            // Assert
            var stored = CpFlightEndpointList.Parse(MobiFlightProperties.Settings.Default.CpFlightEndpoints);
            Assert.HasCount(1, stored);
            Assert.AreEqual("COM5", stored[0].Port);
            Assert.IsFalse(MobiFlightProperties.Settings.Default.CpFlightAutoDetect);
            mockExecutionManager.Verify(m => m.RestartJoystickManager(), Times.Never);
            Assert.HasCount(1, publishedUpdates);
            Assert.IsNotEmpty(publishedUpdates[0].Problems);
        }

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        public void Handle_ShouldRefuseTcpAndKeepStoredSettings_WhenModelIsUsbOnly(string model)
        {
            // Arrange
            var command = new CommandUpdateCpFlightSettings
            {
                Endpoints = [new CpFlightEndpoint { Name = "1", Model = model, Type = CpFlightEndpointType.Tcp, Host = "192.168.1.40", TcpPort = 4500 }],
                AutoDetect = false,
            };

            // Act
            handler.Handle(command);

            // Assert
            Assert.AreEqual("[]", MobiFlightProperties.Settings.Default.CpFlightEndpoints);
            mockExecutionManager.Verify(m => m.RestartJoystickManager(), Times.Never);
            Assert.HasCount(1, publishedUpdates[0].Problems);
            Assert.AreEqual(CpFlightProblemCode.ConnectionNotSupported, publishedUpdates[0].Problems[0].Code);
            Assert.AreEqual("1", publishedUpdates[0].Problems[0].Name);
        }

        [TestMethod]
        [DataRow("MCP737EL", CpFlightEndpointType.Serial)]
        [DataRow("MCP737NG", CpFlightEndpointType.Serial)]
        [DataRow("MCP737PRO", CpFlightEndpointType.Serial)]
        [DataRow("MCP737PRO", CpFlightEndpointType.Tcp)]
        public void Handle_ShouldStoreTheEndpoint_WhenModelSupportsTheConnection(string model, CpFlightEndpointType type)
        {
            // Arrange
            var endpoint = new CpFlightEndpoint { Name = "1", Model = model, Type = type, Port = "COM5", Host = "192.168.1.40", TcpPort = 4500 };

            // Act
            handler.Handle(new CommandUpdateCpFlightSettings { Endpoints = [endpoint], AutoDetect = false });

            // Assert
            Assert.IsEmpty(publishedUpdates[0].Problems);
            var stored = CpFlightEndpointList.Parse(MobiFlightProperties.Settings.Default.CpFlightEndpoints);
            Assert.HasCount(1, stored);
            Assert.AreEqual(model, stored[0].Model);
            Assert.AreEqual(type, stored[0].Type);
        }

        [TestMethod]
        public void Handle_ShouldStoreEmptyList_WhenAllPanelsAreRemoved()
        {
            // Arrange
            MobiFlightProperties.Settings.Default.CpFlightEndpoints =
                CpFlightEndpointList.Serialize([new CpFlightEndpoint { Name = "1", Port = "COM5" }]);
            var command = new CommandUpdateCpFlightSettings { Endpoints = [], AutoDetect = false };

            // Act
            handler.Handle(command);

            // Assert
            Assert.IsEmpty(CpFlightEndpointList.Parse(MobiFlightProperties.Settings.Default.CpFlightEndpoints));
            mockExecutionManager.Verify(m => m.RestartJoystickManager(), Times.Once);
        }

        [TestMethod]
        public void Handle_ShouldStillPublishSettings_WhenRestartFails()
        {
            // Arrange
            mockExecutionManager.Setup(m => m.RestartJoystickManager()).Throws(new InvalidOperationException("restart failed"));
            var command = new CommandUpdateCpFlightSettings
            {
                Endpoints = [new CpFlightEndpoint { Name = "1", Port = "COM5" }],
                AutoDetect = false,
            };

            // Act
            handler.Handle(command);

            // Assert
            Assert.HasCount(1, CpFlightEndpointList.Parse(MobiFlightProperties.Settings.Default.CpFlightEndpoints));
            Assert.HasCount(1, publishedUpdates);
        }

        [TestMethod]
        public void Handle_ShouldReportProblem_WhenEndpointListIsMissing()
        {
            // Arrange
            var command = new CommandUpdateCpFlightSettings { Endpoints = null, AutoDetect = false };

            // Act
            handler.Handle(command);

            // Assert
            mockExecutionManager.Verify(m => m.RestartJoystickManager(), Times.Never);
            Assert.HasCount(1, publishedUpdates);
            Assert.HasCount(1, publishedUpdates[0].Problems);
            Assert.AreEqual(CpFlightProblemCode.ListMissing, publishedUpdates[0].Problems[0].Code);
        }

        #endregion

        #region Failures

        private CpFlightSettingsHandler HandlerWhosePublishFails()
            => new(
                () => mockExecutionManager.Object,
                update => throw new InvalidOperationException("The message exchange is not available."),
                () => new List<CpFlightPortOption>());

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenSettingsAreRequestedAndPublishingFails()
        {
            // Arrange
            var failingHandler = HandlerWhosePublishFails();

            // Act
            failingHandler.Handle(new CommandRequestCpFlightSettings());

            // Assert
            Assert.IsEmpty(publishedUpdates);
        }

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenTheListIsMissingAndPublishingFails()
        {
            // Arrange
            var failingHandler = HandlerWhosePublishFails();

            // Act
            failingHandler.Handle(new CommandUpdateCpFlightSettings { Endpoints = null, AutoDetect = false });

            // Assert
            mockExecutionManager.Verify(m => m.RestartJoystickManager(), Times.Never);
        }

        [TestMethod]
        public void Handle_ShouldStillRestartControllers_WhenPublishingFailsAfterTheSave()
        {
            // Arrange
            var failingHandler = HandlerWhosePublishFails();
            var command = new CommandUpdateCpFlightSettings
            {
                Endpoints = [new CpFlightEndpoint { Name = "1", Port = "COM5" }],
                AutoDetect = false,
            };

            // Act
            failingHandler.Handle(command);

            // Assert
            Assert.HasCount(1, CpFlightEndpointList.Parse(MobiFlightProperties.Settings.Default.CpFlightEndpoints));
            mockExecutionManager.Verify(m => m.RestartJoystickManager(), Times.Once);
        }

        #endregion

        #region Capture

        /// <summary>One panel that is being captured, as the joystick manager reports it.</summary>
        private static CpFlightCaptureState RecordingPanel(bool isActive = true)
            => new("MCP737EL", "1", isActive, "cpflight-capture_MCP737EL_20261227_120000.log");

        /// <summary>A handler whose capture side is replaced, so no joystick manager or file explorer is needed.</summary>
        private CpFlightSettingsHandler CaptureHandler(
            List<CpFlightCaptureUpdate> publishedCaptures,
            List<CpFlightCaptureState> running,
            Func<string, string, string, bool> addMark = null,
            Action<string> openFolder = null)
            => new(
                () => mockExecutionManager.Object,
                update => publishedUpdates.Add(update),
                () => [],
                () => { },
                publishedCaptures.Add,
                () => running,
                addMark ?? ((model, name, text) => true),
                openFolder ?? (folder => { }));

        [TestMethod]
        public void Handle_ShouldPublishTheCaptureState_WhenSettingsAreRequested()
        {
            // Arrange
            var captures = new List<CpFlightCaptureUpdate>();
            var capturingHandler = CaptureHandler(captures, [RecordingPanel()]);

            // Act
            capturingHandler.Handle(new CommandRequestCpFlightSettings());

            // Assert: the dialog learns in the same go which panels record, by file name only.
            Assert.HasCount(1, captures);
            var status = captures[0].Captures.Single();
            Assert.AreEqual("MCP737EL", status.Model);
            Assert.AreEqual("1", status.Name);
            Assert.IsTrue(status.IsActive);
            Assert.AreEqual("cpflight-capture_MCP737EL_20261227_120000.log", status.FileName);
        }

        [TestMethod]
        public void Handle_ShouldPublishOnlyTheCaptureState_WhenCapturesAreRequested()
        {
            // Arrange
            var captures = new List<CpFlightCaptureUpdate>();
            var capturingHandler = CaptureHandler(captures, [RecordingPanel(isActive: false)]);

            // Act
            capturingHandler.Handle(new CommandRequestCpFlightCaptures());

            // Assert: no port listing and no settings message, and a stopped capture is reported as stopped.
            Assert.IsEmpty(publishedUpdates);
            Assert.HasCount(1, captures);
            Assert.IsFalse(captures[0].Captures.Single().IsActive);
        }

        [TestMethod]
        public void Handle_ShouldPublishAnEmptyList_WhenNoPanelIsCapturing()
        {
            // Arrange
            var captures = new List<CpFlightCaptureUpdate>();
            var capturingHandler = CaptureHandler(captures, []);

            // Act
            capturingHandler.Handle(new CommandRequestCpFlightCaptures());

            // Assert
            Assert.HasCount(1, captures);
            Assert.IsEmpty(captures[0].Captures);
        }

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenTheCaptureStateCannotBeRead()
        {
            // Arrange
            var captures = new List<CpFlightCaptureUpdate>();
            var failingHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, update => publishedUpdates.Add(update), () => [], () => { },
                captures.Add, () => throw new InvalidOperationException("manager bug"));

            // Act
            failingHandler.Handle(new CommandRequestCpFlightCaptures());

            // Assert
            Assert.IsEmpty(captures);
        }

        [TestMethod]
        public void Handle_ShouldPassTheNoteToThePanel_WhenAMarkIsAdded()
        {
            // Arrange
            var calls = new List<(string Model, string Name, string Text)>();
            var captures = new List<CpFlightCaptureUpdate>();
            var capturingHandler = CaptureHandler(captures, [RecordingPanel()], (model, name, text) =>
            {
                calls.Add((model, name, text));
                return true;
            });

            // Act
            capturingHandler.Handle(new CommandAddCpFlightCaptureMark
            {
                Model = "MCP737EL",
                Name = "1",
                Text = "turned the NAV1 standby knob right three clicks",
            });

            // Assert: the note goes to the right panel, and the dialog gets the capture state again.
            Assert.HasCount(1, calls);
            Assert.AreEqual(("MCP737EL", "1", "turned the NAV1 standby knob right three clicks"), calls[0]);
            Assert.HasCount(1, captures);
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("   ")]
        public void Handle_ShouldIgnoreTheNote_WhenItIsEmpty(string text)
        {
            // Arrange
            var calls = 0;
            var captures = new List<CpFlightCaptureUpdate>();
            var capturingHandler = CaptureHandler(captures, [RecordingPanel()], (model, name, note) =>
            {
                calls++;
                return true;
            });

            // Act
            capturingHandler.Handle(new CommandAddCpFlightCaptureMark { Model = "MCP737EL", Name = "1", Text = text });

            // Assert
            Assert.AreEqual(0, calls);
            Assert.IsEmpty(captures);
        }

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenThePanelIsNotCapturing()
        {
            // Arrange: the panel answers false when it is not capturing (capture off, panel not running, size limit reached)
            var captures = new List<CpFlightCaptureUpdate>();
            var capturingHandler = CaptureHandler(captures, [], (model, name, text) => false);

            // Act
            capturingHandler.Handle(new CommandAddCpFlightCaptureMark { Model = "MCP737EL", Name = "9", Text = "note" });

            // Assert: the owner still gets the current state, which shows nothing recording.
            Assert.HasCount(1, captures);
            Assert.IsEmpty(captures[0].Captures);
        }

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenAddingTheNoteFails()
        {
            // Arrange
            var captures = new List<CpFlightCaptureUpdate>();
            var failingHandler = CaptureHandler(captures, [RecordingPanel()],
                (model, name, text) => throw new InvalidOperationException("disk gone"));

            // Act
            failingHandler.Handle(new CommandAddCpFlightCaptureMark { Model = "MCP737EL", Name = "1", Text = "note" });

            // Assert
            Assert.HasCount(1, captures);
        }

        [TestMethod]
        public void Handle_ShouldOpenTheCaptureFolder_WhenTheOwnerAsksForIt()
        {
            // Arrange
            var opened = new List<string>();
            var capturingHandler = CaptureHandler([], [], openFolder: opened.Add);

            // Act
            capturingHandler.Handle(new CommandOpenCpFlightCaptureFolder());

            // Assert: the folder is the one the capture writer uses, and it exists afterwards.
            Assert.HasCount(1, opened);
            Assert.AreEqual("CpFlightCaptures", System.IO.Path.GetFileName(opened[0]));
            Assert.IsTrue(System.IO.Directory.Exists(opened[0]));
        }

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenTheCaptureFolderCannotBeOpened()
        {
            // Arrange
            var failingHandler = CaptureHandler([], [], openFolder: folder => throw new InvalidOperationException("no shell"));

            // Act and assert: nothing escapes
            failingHandler.Handle(new CommandOpenCpFlightCaptureFolder());
        }

        [TestMethod]
        public void Handle_ShouldStoreTheCaptureSwitch_WhenTheListHasCaptureOn()
        {
            // Arrange
            var command = new CommandUpdateCpFlightSettings
            {
                Endpoints = [new CpFlightEndpoint { Name = "1", Port = "COM5", CaptureTraffic = true }],
                AutoDetect = false,
            };

            // Act
            handler.Handle(command);

            // Assert: the switch survives the round trip through the saved settings.
            var stored = CpFlightEndpointList.Parse(MobiFlightProperties.Settings.Default.CpFlightEndpoints);
            Assert.HasCount(1, stored);
            Assert.IsTrue(stored[0].CaptureTraffic);
        }

        #endregion
    }
}
