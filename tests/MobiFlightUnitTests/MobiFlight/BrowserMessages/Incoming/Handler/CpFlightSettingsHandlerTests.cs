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
            Assert.AreEqual("MCP737EL", update.DefaultModel);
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

        /// <summary>The description of a CDU for one side; only the side matters here.</summary>
        private static CpFlightDeviceDescription CduSide(string id, string label)
            => new("CDU737PRO", "CDU737PRO " + id, [], [], [], connections: [CpFlightEndpointType.Tcp],
                cdu: new CpFlightCduInfo(new CpFlightCduSide(id, label, "/feed/" + id), new CpFlightCduMessages("!", "^", [], ""), new CpFlightCduScreenInfo(), new CpFlightCduLampsInfo("[Lamps]", "1", "0", [])));

        [TestMethod]
        [DataRow("FO", true)]
        [DataRow("OBS", false)]
        public void Handle_ShouldOfferAndCheckTheSides_WhenTheModelHasThem(string side, bool expectedAccepted)
        {
            // Arrange
            CpFlightDeviceCatalog.Use([ModelOnly("MCP737EL", CpFlightEndpointType.Serial), CduSide("CAPT", "Captain"), CduSide("FO", "First officer")]);
            var endpoint = new CpFlightEndpoint { Name = "1", Model = "CDU737PRO", Type = CpFlightEndpointType.Tcp, Host = "192.168.1.50", TcpPort = 6000, Side = side };

            // Act
            handler.Handle(new CommandUpdateCpFlightSettings { Endpoints = [endpoint], AutoDetect = false });

            // Assert: the CDU is one model with two sides, and the panel has none.
            var update = publishedUpdates[0];
            CollectionAssert.AreEqual(new[] { "CAPT", "FO" }, update.Models.Single(model => model.Model == "CDU737PRO").Sides.Select(option => option.Id).ToArray());
            Assert.IsEmpty(update.Models.Single(model => model.Model == "MCP737EL").Sides);
            CollectionAssert.AreEqual(expectedAccepted ? [] : new[] { CpFlightProblemCode.SideInvalid }, update.Problems.Select(problem => problem.Code).ToArray());
            var stored = CpFlightEndpointList.Parse(MobiFlightProperties.Settings.Default.CpFlightEndpoints);
            CollectionAssert.AreEqual(expectedAccepted ? new[] { side } : [], stored.Select(item => item.Side).ToArray());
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
        public void Handle_ShouldRefreshPortsBeforeTheRestart_WhenListIsValid()
        {
            // Arrange
            List<string> calls = [];
            mockExecutionManager.Setup(m => m.RefreshCpFlightPorts()).Callback(() => calls.Add("ports"));
            mockExecutionManager.Setup(m => m.RestartJoystickManager()).Callback(() => calls.Add("restart"));

            // Act
            handler.Handle(new CommandUpdateCpFlightSettings { Endpoints = [new CpFlightEndpoint { Name = "1", Port = "COM5" }] });

            // Assert
            CollectionAssert.AreEqual(new List<string> { "ports", "restart" }, calls);
        }

        [TestMethod]
        public void Handle_ShouldStillRestartControllers_WhenRefreshingPortsFails()
        {
            // Arrange
            mockExecutionManager.Setup(m => m.RefreshCpFlightPorts()).Throws(new InvalidOperationException("refresh failed"));

            // Act
            handler.Handle(new CommandUpdateCpFlightSettings { Endpoints = [new CpFlightEndpoint { Name = "1", Port = "COM5" }] });

            // Assert
            mockExecutionManager.Verify(m => m.RestartJoystickManager(), Times.Once);
            Assert.HasCount(1, publishedUpdates);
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

        /// <summary>An output that can be switched off and on with the given commands.</summary>
        private static CpFlightOutputInfo TwoStates(string id, string offCommand, string onCommand, bool verifyAfterSend = true)
            => new(id, new Dictionary<int, string> { [0] = offCommand, [1] = onCommand }, verifyAfterSend);

        [TestMethod]
        public void Handle_ShouldPublishTheChecklistOfTheModel_WhenItIsRequested()
        {
            // Arrange
            var published = new List<CpFlightChecklistUpdate>();
            var device = new CpFlightDeviceDescription(
                "MCP737EL", "MCP737EL panel",
                [
                    new CpFlightKeyInfo("K021", "N1", CpFlightKeyKind.Momentary, 21),
                    new CpFlightKeyInfo("K017", "FD F/O ON", CpFlightKeyKind.SwitchOn, 17, "FD F/O"),
                    new CpFlightKeyInfo("K018", "FD F/O OFF", CpFlightKeyKind.SwitchOff, groupLabel: "FD F/O"),
                ],
                [],
                [new CpFlightDisplayInfo("V03", "LCD HEADING", "HEADING")],
                encoders: [new CpFlightEncoderInfo("V03", "HEADING", 50)]);
            var checklistHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishChecklist: published.Add,
                findDevice: model => model == "MCP737EL" ? device : null);

            // Act
            checklistHandler.Handle(new CommandRequestCpFlightChecklist { Model = "MCP737EL" });

            // Assert: kind names are what the dialog words its instruction from.
            Assert.HasCount(1, published);
            Assert.AreEqual("MCP737EL", published[0].Model);
            CollectionAssert.AreEqual(
                new[] { "Button N1", "Switch FD F/O", "Knob HEADING" },
                published[0].Steps.Select(step => $"{step.Kind} {step.Label}").ToArray());
        }

        [TestMethod]
        public void Handle_ShouldPublishAnEmptyChecklist_WhenTheModelHasNoDeviceFile()
        {
            // Arrange
            var published = new List<CpFlightChecklistUpdate>();
            var checklistHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishChecklist: published.Add, findDevice: model => null);

            // Act
            checklistHandler.Handle(new CommandRequestCpFlightChecklist { Model = "HOMEMADE" });

            // Assert: the dialog then offers only the free note box.
            Assert.HasCount(1, published);
            Assert.AreEqual("HOMEMADE", published[0].Model);
            Assert.IsEmpty(published[0].Steps);
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("  ")]
        public void Handle_ShouldPublishNothing_WhenTheChecklistModelIsMissing(string model)
        {
            // Arrange
            var published = new List<CpFlightChecklistUpdate>();
            var checklistHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishChecklist: published.Add, findDevice: m => null);

            // Act
            checklistHandler.Handle(new CommandRequestCpFlightChecklist { Model = model });

            // Assert
            Assert.IsEmpty(published);
        }

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenTheChecklistCannotBeBuilt()
        {
            // Arrange
            var published = new List<CpFlightChecklistUpdate>();
            var failingHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishChecklist: published.Add,
                findDevice: model => throw new InvalidOperationException("catalogue bug"));

            // Act
            failingHandler.Handle(new CommandRequestCpFlightChecklist { Model = "MCP737EL" });

            // Assert
            Assert.IsEmpty(published);
        }

        [TestMethod]
        public void Handle_ShouldListThePlainLedsAsOutputSteps_WhenTheChecklistIsRequested()
        {
            // Arrange
            var published = new List<CpFlightChecklistUpdate>();
            var device = new CpFlightDeviceDescription(
                "MCP737EL", "MCP737EL panel",
                [],
                [
                    TwoStates("N1", "L1121", "L0121"),
                    TwoStates("BATTERY", "L1195", "L0195", verifyAfterSend: false),
                    TwoStates("SPEED", "L1122", "L0122"),
                ],
                []);
            var checklistHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishChecklist: published.Add, findDevice: model => device);

            // Act
            checklistHandler.Handle(new CommandRequestCpFlightChecklist { Model = "MCP737EL" });

            // Assert
            Assert.HasCount(1, published);
            CollectionAssert.AreEqual(
                new[] { "Led N1", "Led SPEED" },
                published[0].OutputSteps.Select(step => $"{step.Kind} {step.Label}").ToArray());
        }

        [TestMethod]
        public void Handle_ShouldListTheWindowTestValuesAsDisplaySteps_WhenTheChecklistIsRequested()
        {
            // Arrange
            var published = new List<CpFlightChecklistUpdate>();
            var device = new CpFlightDeviceDescription(
                "MCP737EL", "MCP737EL panel",
                [],
                [],
                [
                    new CpFlightDisplayInfo("V03", "LCD HEADING", "HEADING", testValues: ["188", "359"],
                        format: new CpFlightDisplayFormat(CpFlightDisplayFormatKind.Degrees)),
                    new CpFlightDisplayInfo("V09", "LCD UNKNOWN", "UNKNOWN", testValues: ["188", "359"]),
                ]);
            var checklistHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishChecklist: published.Add, findDevice: model => device);

            // Act
            checklistHandler.Handle(new CommandRequestCpFlightChecklist { Model = "MCP737EL" });

            // Assert: two values for the window the test knows, none for the one it has no rule for.
            Assert.HasCount(1, published);
            CollectionAssert.AreEqual(
                new[] { "LCD HEADING|HEADING|188", "LCD HEADING|HEADING|359" },
                published[0].DisplaySteps.Select(step => $"{step.DisplayId}|{step.Label}|{step.Value}").ToArray());
        }

        [TestMethod]
        public void Handle_ShouldNameTheOutputsAWindowSetsFirst_WhenTheChecklistIsRequested()
        {
            // Arrange
            var published = new List<CpFlightChecklistUpdate>();
            var device = new CpFlightDeviceDescription(
                "MCP737EL", "MCP737EL panel",
                [],
                [TwoStates("V/S WINDOW", "X1005", "X1105", verifyAfterSend: false)],
                [new CpFlightDisplayInfo("V05", "LCD VERTICAL SPEED", "VERTICAL SPEED", "",
                    beforeTest: [new CpFlightOutputRequirement("V/S WINDOW", 1)], testValues: ["1800", "-5800"], startValue: "1800",
                    format: new CpFlightDisplayFormat(CpFlightDisplayFormatKind.SignedNumber, min: -6000, max: 6000, digits: 4))]);
            var checklistHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishChecklist: published.Add, findDevice: model => device);

            // Act
            checklistHandler.Handle(new CommandRequestCpFlightChecklist { Model = "MCP737EL" });

            // Assert
            Assert.HasCount(2, published[0].DisplaySteps);
            Assert.IsTrue(published[0].DisplaySteps.All(step => step.Prerequisites.SequenceEqual(new[] { "V/S WINDOW" })));
        }

        [TestMethod]
        public void Handle_ShouldPassTheWindowValueOn_WhenAWindowTestValueIsRequested()
        {
            // Arrange
            var requests = new List<string>();
            var testHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                setTestOutput: (model, name, moduleId, outputId, on, value, leaveAsIs) =>
                {
                    requests.Add($"{outputId}|{value}");
                    return CpFlightTestOutputResult.Ok;
                },
                isConfigRunning: () => false,
                publishTestResult: _ => { });

            // Act
            testHandler.Handle(new CommandSetCpFlightTestOutput
            {
                Model = "MCP737EL", Name = "1", OutputId = "LCD HEADING", On = true, Value = "188",
            });

            // Assert
            CollectionAssert.AreEqual(new[] { "LCD HEADING|188" }, requests);
        }

        [TestMethod]
        public void Handle_ShouldResetThePanelWithThatModelAndName_WhenResetIsRequested()
        {
            // Arrange
            var resets = new List<string>();
            var resetHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                resetPanel: (model, name) => { resets.Add($"{model}|{name}"); return true; });

            // Act
            resetHandler.Handle(new CommandResetCpFlightPanel { Model = "MCP737EL", Name = "1" });

            // Assert
            CollectionAssert.AreEqual(new[] { "MCP737EL|1" }, resets);
        }

        [TestMethod]
        public void Handle_ShouldResetWhileAConfigIsRunning_WhenResetIsRequested()
        {
            // Arrange: reset is the way out of odd panel behaviour, so a running config does not block it.
            var resets = new List<string>();
            var resetHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                resetPanel: (model, name) => { resets.Add(name); return true; },
                isConfigRunning: () => true);

            // Act
            resetHandler.Handle(new CommandResetCpFlightPanel { Model = "MCP737EL", Name = "1" });

            // Assert
            Assert.HasCount(1, resets);
        }

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenTheResetFails()
        {
            // Arrange
            var failingHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                resetPanel: (model, name) => throw new InvalidOperationException("port gone"));

            // Act
            failingHandler.Handle(new CommandResetCpFlightPanel { Model = "MCP737EL", Name = "1" });

            // Assert: reaching this line without an exception is the check.
            Assert.IsNotNull(failingHandler);
        }

        [TestMethod]
        public void Handle_ShouldSwitchTheOutputAndAnswerOk_WhenNoConfigIsRunning()
        {
            // Arrange
            var switched = new List<string>();
            var answers = new List<CpFlightOutputTestResult>();
            var testHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                setTestOutput: (model, name, moduleId, outputId, on, value, leaveAsIs) =>
                {
                    switched.Add($"{model}|{name}|{outputId}|{on}");
                    return CpFlightTestOutputResult.Ok;
                },
                isConfigRunning: () => false,
                publishTestResult: answers.Add);

            // Act
            testHandler.Handle(new CommandSetCpFlightTestOutput { Model = "MCP737EL", Name = "1", OutputId = "N1", On = true });

            // Assert
            CollectionAssert.AreEqual(new[] { "MCP737EL|1|N1|True" }, switched);
            Assert.HasCount(1, answers);
            Assert.AreEqual("Ok", answers[0].Result);
            Assert.AreEqual("N1", answers[0].OutputId);
        }

        [TestMethod]
        public void Handle_ShouldRefuseTheOutputTestAndSendNothing_WhenAConfigIsRunning()
        {
            // Arrange
            var switched = new List<string>();
            var answers = new List<CpFlightOutputTestResult>();
            var testHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                setTestOutput: (model, name, moduleId, outputId, on, value, leaveAsIs) => { switched.Add(outputId); return CpFlightTestOutputResult.Ok; },
                isConfigRunning: () => true,
                publishTestResult: answers.Add);

            // Act
            testHandler.Handle(new CommandSetCpFlightTestOutput { Model = "MCP737EL", Name = "1", OutputId = "N1", On = true });

            // Assert
            Assert.IsEmpty(switched);
            Assert.HasCount(1, answers);
            Assert.AreEqual("ConfigRunning", answers[0].Result);
        }

        [TestMethod]
        [DataRow(CpFlightTestOutputResult.NoPanel, "NoPanel")]
        [DataRow(CpFlightTestOutputResult.NotReady, "NotReady")]
        [DataRow(CpFlightTestOutputResult.NotAllowed, "NotAllowed")]
        public void Handle_ShouldPassOnWhyThePanelRefused_WhenTheOutputCannotBeSwitched(CpFlightTestOutputResult panelAnswer, string expected)
        {
            // Arrange
            var answers = new List<CpFlightOutputTestResult>();
            var testHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                setTestOutput: (model, name, moduleId, outputId, on, value, leaveAsIs) => panelAnswer,
                isConfigRunning: () => false,
                publishTestResult: answers.Add);

            // Act
            testHandler.Handle(new CommandSetCpFlightTestOutput { Model = "MCP737EL", Name = "1", OutputId = "BATTERY", On = true });

            // Assert
            Assert.HasCount(1, answers);
            Assert.AreEqual(expected, answers[0].Result);
        }

        [TestMethod]
        public void Handle_ShouldAnswerNotReadyAndNotThrow_WhenSwitchingTheOutputFails()
        {
            // Arrange
            var answers = new List<CpFlightOutputTestResult>();
            var testHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                setTestOutput: (model, name, moduleId, outputId, on, value, leaveAsIs) => throw new InvalidOperationException("port gone"),
                isConfigRunning: () => false,
                publishTestResult: answers.Add);

            // Act
            testHandler.Handle(new CommandSetCpFlightTestOutput { Model = "MCP737EL", Name = "1", OutputId = "N1", On = true });

            // Assert
            Assert.HasCount(1, answers);
            Assert.AreEqual("NotReady", answers[0].Result);
        }

        [TestMethod]
        public void Handle_ShouldPassLeaveAsIsOn_WhenAWindowSwitchIsRequested()
        {
            // Arrange
            var requests = new List<string>();
            var testHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                setTestOutput: (model, name, moduleId, outputId, on, value, leaveAsIs) =>
                {
                    requests.Add($"{outputId}|{on}|{leaveAsIs}");
                    return CpFlightTestOutputResult.Ok;
                },
                isConfigRunning: () => false,
                publishTestResult: _ => { });

            // Act
            testHandler.Handle(new CommandSetCpFlightTestOutput
            {
                Model = "MCP737EL", Name = "1", OutputId = "V/S WINDOW", On = true, LeaveAsIs = true,
            });

            // Assert
            CollectionAssert.AreEqual(new[] { "V/S WINDOW|True|True" }, requests);
        }

        [TestMethod]
        public void Handle_ShouldPrepareTheWindowOfThatPanel_WhenAKnobStepStarts()
        {
            // Arrange
            var requests = new List<string>();
            var answers = new List<CpFlightOutputTestResult>();
            var windowHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                prepareWindow: (model, name, moduleId, displayId, prepare) =>
                {
                    requests.Add($"{model}|{name}|{displayId}|{prepare}");
                    return CpFlightTestOutputResult.Ok;
                },
                isConfigRunning: () => false,
                publishTestResult: answers.Add);

            // Act
            windowHandler.Handle(new CommandPrepareCpFlightWindow
            {
                Model = "MCP737EL", Name = "1", DisplayId = "LCD VERTICAL SPEED", Prepare = true,
            });

            // Assert
            CollectionAssert.AreEqual(new[] { "MCP737EL|1|LCD VERTICAL SPEED|True" }, requests);
            Assert.HasCount(1, answers);
            Assert.AreEqual("Ok", answers[0].Result);
            Assert.AreEqual("LCD VERTICAL SPEED", answers[0].OutputId);
        }

        [TestMethod]
        public void Handle_ShouldRefuseToPrepareTheWindow_WhenAConfigIsRunning()
        {
            // Arrange
            var requests = new List<string>();
            var answers = new List<CpFlightOutputTestResult>();
            var windowHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                prepareWindow: (model, name, moduleId, displayId, prepare) =>
                {
                    requests.Add(displayId);
                    return CpFlightTestOutputResult.Ok;
                },
                isConfigRunning: () => true,
                publishTestResult: answers.Add);

            // Act
            windowHandler.Handle(new CommandPrepareCpFlightWindow { Model = "MCP737EL", Name = "1", DisplayId = "LCD VERTICAL SPEED", Prepare = true });

            // Assert
            Assert.IsEmpty(requests);
            Assert.AreEqual("ConfigRunning", answers[0].Result);
        }

        [TestMethod]
        public void Handle_ShouldAnswerNotReadyAndNotThrow_WhenPreparingTheWindowFails()
        {
            // Arrange
            var answers = new List<CpFlightOutputTestResult>();
            var windowHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                prepareWindow: (model, name, moduleId, displayId, prepare) => throw new InvalidOperationException("port gone"),
                isConfigRunning: () => false,
                publishTestResult: answers.Add);

            // Act
            windowHandler.Handle(new CommandPrepareCpFlightWindow { Model = "MCP737EL", Name = "1", DisplayId = "LCD VERTICAL SPEED", Prepare = false });

            // Assert
            Assert.AreEqual("NotReady", answers[0].Result);
        }

        [TestMethod]
        public void Handle_ShouldGiveEachKnobStepItsWindowAndWhatIsSwitchedOnForIt_WhenTheChecklistIsRequested()
        {
            // Arrange
            var published = new List<CpFlightChecklistUpdate>();
            var device = new CpFlightDeviceDescription(
                "MCP737EL", "MCP737EL panel",
                [],
                [
                    TwoStates("V/S WINDOW", "X1005", "X1105", verifyAfterSend: false),
                    TwoStates("V/S", "L1131", "L0131"),
                ],
                [
                    new CpFlightDisplayInfo("V03", "LCD HEADING", "HEADING"),
                    new CpFlightDisplayInfo("V05", "LCD VERTICAL SPEED", "VERTICAL SPEED", "",
                        beforeTest: [new CpFlightOutputRequirement("V/S WINDOW", 1), new CpFlightOutputRequirement("V/S", 1)],
                        afterTest: [new CpFlightOutputRequirement("V/S", 0), new CpFlightOutputRequirement("V/S WINDOW", 0)],
                        startValue: "1800",
                        format: new CpFlightDisplayFormat(CpFlightDisplayFormatKind.SignedNumber, min: -6000, max: 6000, digits: 4)),
                ],
                encoders: [new CpFlightEncoderInfo("V03", "HEADING", 50), new CpFlightEncoderInfo("V05", "VERTICAL SPEED", 52)]);
            var checklistHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishChecklist: published.Add, findDevice: model => device);

            // Act
            checklistHandler.Handle(new CommandRequestCpFlightChecklist { Model = "MCP737EL" });

            // Assert: only the V/S knob step carries a window preparation; the capture card gets each switch once.
            var knobs = published[0].Steps.Where(step => step.Kind == "Knob").ToList();
            Assert.HasCount(2, knobs);
            Assert.IsEmpty(knobs[0].BeforeTest);
            Assert.AreEqual("LCD VERTICAL SPEED", knobs[1].DisplayId);
            CollectionAssert.AreEqual(new[] { "V/S WINDOW", "V/S" }, knobs[1].BeforeTest);
            Assert.AreEqual("1800", knobs[1].StartValue);
            CollectionAssert.AreEqual(new[] { "V/S WINDOW", "V/S" }, published[0].WindowOutputs);
        }

        [TestMethod]
        public void Handle_ShouldEndTheOutputTestOfThatPanel_WhenEndIsRequested()
        {
            // Arrange
            var ended = new List<string>();
            var endHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, endOutputTest: (model, name, moduleId) => ended.Add($"{model}|{name}"));

            // Act
            endHandler.Handle(new CommandEndCpFlightOutputTest { Model = "MCP737EL", Name = "1" });

            // Assert
            CollectionAssert.AreEqual(new[] { "MCP737EL|1" }, ended);
        }

        [TestMethod]
        public void Handle_ShouldNotThrow_WhenEndingTheOutputTestFails()
        {
            // Arrange
            var failingHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                endOutputTest: (model, name, moduleId) => throw new InvalidOperationException("port gone"));

            // Act
            failingHandler.Handle(new CommandEndCpFlightOutputTest { Model = "MCP737EL", Name = "1" });

            // Assert: reaching this line without an exception is the check.
            Assert.IsNotNull(failingHandler);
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

        #region Checklists and output tests of chained modules

        [TestMethod]
        public void Handle_ShouldPublishTheChecklistOfTheModule_WhenTheRequestNamesOne()
        {
            // Arrange
            var published = new List<CpFlightChecklistUpdate>();
            var module = new CpFlightDeviceDescription("NAV737", "NAV radio",
                [new CpFlightKeyInfo("Z00022", "NAV1 TEST", CpFlightKeyKind.Momentary, 1, releaseCommand: "Z00023")],
                [], [],
                values: [new CpFlightValueInfo("FREQUENCY", "NAV1 FREQUENCY", CpFlightValueKind.NavFrequency, 48, ["E003502"], testValues: ["110.30"])]);
            var checklistHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishChecklist: published.Add, findDevice: model => null,
                findModule: moduleId => moduleId == "NAV1" ? module : null);

            // Act
            checklistHandler.Handle(new CommandRequestCpFlightChecklist { Model = "MCP737PRO", ModuleId = "NAV1" });

            // Assert
            Assert.HasCount(1, published);
            Assert.AreEqual("MCP737PRO", published[0].Model);
            Assert.AreEqual("NAV1", published[0].ModuleId);
            CollectionAssert.AreEqual(new[] { "HoldButton NAV1 TEST", "Value NAV1 FREQUENCY" },
                published[0].Steps.Select(step => $"{step.Kind} {step.Label}").ToArray());
            Assert.IsGreaterThan(0, published[0].Steps[0].Count);
            Assert.AreEqual("110.30", published[0].Steps[1].Value);
        }

        [TestMethod]
        public void Handle_ShouldPassTheModuleOn_WhenAModuleOutputIsTested()
        {
            // Arrange
            var calls = new List<string>();
            var answers = new List<CpFlightOutputTestResult>();
            var testHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object,
                setTestOutput: (model, name, moduleId, outputId, on, value, leaveAsIs) => { calls.Add($"{moduleId} {outputId}"); return CpFlightTestOutputResult.Ok; },
                endOutputTest: (model, name, moduleId) => calls.Add($"{moduleId} end"),
                isConfigRunning: () => false, publishTestResult: answers.Add);

            // Act
            testHandler.Handle(new CommandSetCpFlightTestOutput { Model = "MCP737PRO", Name = "1", ModuleId = "ASP1", OutputId = "MIC PA LED", On = true });
            testHandler.Handle(new CommandEndCpFlightOutputTest { Model = "MCP737PRO", Name = "1", ModuleId = "ASP1" });

            // Assert
            CollectionAssert.AreEqual(new[] { "ASP1 MIC PA LED", "ASP1 end" }, calls);
            Assert.AreEqual("ASP1", answers.Single().ModuleId);
        }

        [TestMethod]
        public void Handle_ShouldListTheModulesOfACapturingPanel_WhenTheCapturesAreRequested()
        {
            // Arrange
            var published = new List<CpFlightCaptureUpdate>();
            var captureHandler = new CpFlightSettingsHandler(
                () => mockExecutionManager.Object, publishCaptures: published.Add,
                getCaptures: () => [new CpFlightCaptureState("MCP737PRO", "1", true, "a.log", [new CpFlightCaptureModule("EFI1", "CPFlight EFIS737 CAPT")])]);

            // Act
            captureHandler.Handle(new CommandRequestCpFlightCaptures());

            // Assert
            var module = published.Single().Captures.Single().Modules.Single();
            Assert.AreEqual("EFI1", module.Id);
            Assert.AreEqual("CPFlight EFIS737 CAPT", module.Name);
        }

        #endregion
    }
}
