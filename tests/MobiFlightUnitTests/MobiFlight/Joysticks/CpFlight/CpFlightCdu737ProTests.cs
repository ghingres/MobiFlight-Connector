using Microsoft.VisualStudio.TestTools.UnitTesting;
using MobiFlight;
using MobiFlight.Joysticks.Cdu.Tests.Mocks;
using MobiFlight.Joysticks.CpFlight;
using MobiFlight.Scripts;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MobiFlightUnitTests.MobiFlight.Joysticks.CpFlight
{
    [TestClass]
    public class CpFlightCdu737ProTests
    {
        private const string DeviceFolder = "src/MobiFlightConnector/Joysticks/cpflight";
        private const string Model = "CDU737PRO";
        private const string AllLampsOff = "!StLD0000000^";

        /// <summary>A network connection made of lists: it opens in the background as the real one does.</summary>
        private sealed class FakeNetwork : ICpFlightTransport, ICpFlightAsyncOpen
        {
            private readonly Queue<byte[]> incoming = new();

            public List<string> Written { get; } = [];
            public bool IsOpen { get; private set; }
            public bool IsDisposed { get; private set; }
            public int OpenCount { get; private set; }
            /// <summary>When set, connecting fails with this.</summary>
            public Exception ConnectFailure { get; set; }
            /// <summary>When set, sending fails with this.</summary>
            public Exception WriteFailure { get; set; }

            public string ClosedMessage => "closed";

            public Task OpenAsync() => ConnectFailure is null ? Task.CompletedTask : Task.FromException(ConnectFailure);

            public void Open()
            {
                IsOpen = true;
                OpenCount++;
            }

            public void Receive(string text) => incoming.Enqueue(Encoding.Latin1.GetBytes(text));

            public void Drop() => IsOpen = false;

            public int Read(byte[] buffer)
            {
                if (!incoming.TryDequeue(out var chunk)) return 0;
                chunk.CopyTo(buffer, 0);
                return chunk.Length;
            }

            public void Write(byte[] data)
            {
                if (WriteFailure is not null) throw WriteFailure;
                Written.Add(Encoding.Latin1.GetString(data));
            }

            public void Close() => IsOpen = false;

            public void Dispose()
            {
                IsOpen = false;
                IsDisposed = true;
            }
        }

        // The schema library allows a limited number of checks for each run, so the files are read once.
        private static readonly Lazy<List<CpFlightDeviceDescription>> sides = new(ReadSides);

        private readonly FakeNetwork network = new();
        private readonly FakeCduWebsocketHub hub = new();
        private DateTime clock = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        private readonly List<(string Label, int Value)> events = [];

        private static List<CpFlightDeviceDescription> ReadSides()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, DeviceFolder))) directory = directory.Parent;
            Assert.IsNotNull(directory, $"Cannot find {DeviceFolder} above the test folder.");

            var file = Path.Combine(directory.FullName, DeviceFolder, "device.cdu737pro.json");
            var schema = CpFlightDeviceDescriptionLoader.LoadSchema(Path.Combine(directory.FullName, DeviceFolder, CpFlightDeviceDescriptionLoader.SchemaFileName));
            return CpFlightDeviceDescriptionLoader.ParseModel(File.ReadAllText(file), schema, file, name => File.ReadAllText(Path.Combine(directory.FullName, DeviceFolder, name)));
        }

        private CpFlightCdu737Pro Create(string side = "CAPT")
        {
            var device = sides.Value.Single(candidate => candidate.SideId == side);
            var endpoint = new CpFlightEndpoint { Name = "1", Model = Model, Type = CpFlightEndpointType.Tcp, Host = "127.0.0.1", TcpPort = 6000, Side = side };
            var cdu = new CpFlightCdu737Pro(CpFlightJoystickDefinitionBuilder.Build(device), endpoint, device, hub, network, () => clock, sides.Value);
            cdu.OnButtonPressed += (sender, e) => events.Add((e.Device.Label, (int)e.Value));
            return cdu;
        }

        /// <summary>A CDU that is connected and shows the start page; what was sent for that is cleared.</summary>
        private CpFlightCdu737Pro CreateConnected(string side = "CAPT")
        {
            var cdu = Create(side);
            cdu.Connect(IntPtr.Zero);
            cdu.Update();
            network.Written.Clear();
            return cdu;
        }

        /// <summary>A page with a text at the start of a row (counted from 1).</summary>
        private static string PageWith(int row, string text)
        {
            var cells = Enumerable.Range(0, CpFlightCduPage.Rows * CpFlightCduPage.Columns).Select(_ => new JArray()).ToArray();
            for (var i = 0; i < text.Length; i++) cells[(row - 1) * CpFlightCduPage.Columns + i] = new JArray(text[i].ToString(), "w", 0);
            return new JObject { ["Target"] = "Display", ["Data"] = new JArray(cells) }.ToString();
        }

        #region Connection

        [TestMethod]
        public void Update_ShouldSendTheConnectMessageThePageAndTheLamps_WhenTheConnectionIsMade()
        {
            // Arrange
            var cdu = Create();
            cdu.Connect(IntPtr.Zero);

            // Act
            cdu.Update();

            // Assert
            Assert.HasCount(4, network.Written);
            Assert.AreEqual("!KbLt50^", network.Written[0]);
            Assert.StartsWith("!Wr01", network.Written[1]);
            Assert.StartsWith("!Wr14", network.Written[2]);
            Assert.AreEqual(AllLampsOff, network.Written[3]);
        }

        [TestMethod]
        public void Update_ShouldSendNothing_WhenNothingChanged()
        {
            // Arrange
            var cdu = CreateConnected();

            // Act
            cdu.Update();
            cdu.Update();

            // Assert
            Assert.IsEmpty(network.Written);
        }

        [TestMethod]
        public void Update_ShouldRetryAfterThePause_WhenTheCduCannotBeReached()
        {
            // Arrange
            network.ConnectFailure = new IOException("switched off");
            var cdu = Create();
            cdu.Connect(IntPtr.Zero);
            cdu.Update();
            network.ConnectFailure = null;

            // Act / Assert: nothing happens before the retry delay is over.
            cdu.Update();
            cdu.Update();
            Assert.AreEqual(0, network.OpenCount);
            clock += TimeSpan.FromSeconds(4);
            cdu.Update();
            cdu.Update();
            Assert.AreEqual(1, network.OpenCount);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void Update_ShouldSendThePageAndTheLampsAgain_WhenTheConnectionWasLost(bool whileSending)
        {
            // Arrange
            var cdu = CreateConnected();
            cdu.OnCduData(PageWith(2, "HELLO"));
            cdu.SetOutputDeviceState("EXEC LED", 1);
            cdu.Update();
            if (whileSending)
            {
                network.WriteFailure = new IOException("gone");
                cdu.OnCduData(PageWith(2, "WORLD"));
            }
            else
            {
                network.Drop();
            }

            cdu.Update();
            network.WriteFailure = null;
            network.Written.Clear();

            // Act
            clock += TimeSpan.FromSeconds(4);
            cdu.Update();
            cdu.Update();

            // Assert
            Assert.HasCount(4, network.Written);
            Assert.Contains(whileSending ? "WORLD" : "HELLO", network.Written[1]);
            Assert.AreEqual("!StLD1000000^", network.Written[3]);
        }

        [TestMethod]
        public void ResetPanel_ShouldConnectAgain_WhenTheUserAsksForIt()
        {
            // Arrange
            var cdu = CreateConnected();

            // Act
            cdu.ResetPanel();
            clock += TimeSpan.FromSeconds(1);
            cdu.Update();
            cdu.Update();

            // Assert
            Assert.AreEqual(2, network.OpenCount);
            Assert.HasCount(4, network.Written);
        }

        [TestMethod]
        public void Shutdown_ShouldClearTheScreenAndLeaveTheFeed_WhenCalled()
        {
            // Arrange
            var cdu = CreateConnected("FO");

            // Act
            cdu.Shutdown();

            // Assert
            Assert.DoesNotContain("M", network.Written[0]);
            Assert.IsTrue(network.IsDisposed);
            Assert.AreEqual("/winwing/cdu-co-pilot", hub.Registered.Single().Path);
            Assert.AreEqual("/winwing/cdu-co-pilot", hub.Unregistered.Single().Path);
        }

        #endregion

        #region Screen and lamps

        [TestMethod]
        public void OnCduData_ShouldSendOnlyTheAreaThatChanged_WhenTheScratchpadIsTyped()
        {
            // Arrange
            var cdu = CreateConnected();
            cdu.OnCduData(PageWith(2, "HELLO"));
            cdu.Update();
            network.Written.Clear();
            var typed = JObject.Parse(PageWith(2, "HELLO"));
            ((JArray)typed["Data"])[13 * CpFlightCduPage.Columns] = new JArray("K", "w", 0);

            // Act
            cdu.OnCduData(typed.ToString());
            cdu.Update();

            // Assert
            Assert.AreEqual("!Wr14@b@wK" + new string(' ', 23) + "^", network.Written.Single());
        }

        [TestMethod]
        public void OnCduData_ShouldSendTheLastPageOnly_WhenSeveralArriveBetweenTwoUpdates()
        {
            // Arrange
            var cdu = CreateConnected();

            // Act
            cdu.OnCduData(PageWith(1, "ONE"));
            cdu.OnCduData(PageWith(1, "TWO"));
            cdu.Update();

            // Assert
            Assert.Contains("TWO", network.Written.Single());
        }

        [TestMethod]
        public void OnCduData_ShouldKeepThePage_WhenTheNewOneIsBroken()
        {
            // Arrange
            var cdu = CreateConnected();

            // Act
            cdu.OnCduData("{ not json");
            cdu.Update();

            // Assert
            Assert.IsEmpty(network.Written);
        }

        [TestMethod]
        public void ShowUserMessage_ShouldShowTheMessage_WhenAScriptStarts()
        {
            // Arrange
            var cdu = CreateConnected();

            // Act
            cdu.ShowUserMessage(UserMessageCodes.STARTING_SCRIPT, "pmdg.py");
            cdu.Update();

            // Assert
            Assert.Contains("PMDG.PY", network.Written[0]);
        }

        [TestMethod]
        public void SetOutputDeviceState_ShouldSendAllLampsTogether_WhenTwoChange()
        {
            // Arrange
            var cdu = CreateConnected();

            // Act
            cdu.SetOutputDeviceState("EXEC LED", 1);
            cdu.SetOutputDeviceState("MSG LED", 1);
            cdu.SetOutputDeviceState("NO SUCH LAMP", 1);
            cdu.UpdateOutputDeviceStates();

            // Assert
            Assert.AreEqual("!StLD1001000^", network.Written.Single());
        }

        [TestMethod]
        public void Stop_ShouldSwitchTheLampsOffAndKeepThePage_WhenTheConfigStops()
        {
            // Arrange
            var cdu = CreateConnected();
            cdu.SetOutputDeviceState("EXEC LED", 1);
            cdu.Update();
            network.Written.Clear();

            // Act
            cdu.Stop();

            // Assert
            Assert.AreEqual(AllLampsOff, network.Written.Single());
        }

        #endregion

        #region Keys

        [TestMethod]
        [DataRow("CAPT", "pLK11", "rLK11")]
        [DataRow("FO", "!pLK12^", "!rLK12^")]
        public void Update_ShouldPressAndReleaseTheButton_WhenAKeyIsPressed(string side, string press, string release)
        {
            // Arrange
            var cdu = CreateConnected(side);

            // Act
            network.Receive(press);
            cdu.Update();
            cdu.Update();
            var whileHeld = events.ToArray();
            network.Receive(release);
            cdu.Update();

            // Assert
            CollectionAssert.AreEqual(new[] { ("L1", (int)MobiFlightButton.InputEvent.PRESS) }, whileHeld);
            CollectionAssert.AreEqual(new[] { ("L1", (int)MobiFlightButton.InputEvent.PRESS), ("L1", (int)MobiFlightButton.InputEvent.RELEASE) }, events);
        }

        [TestMethod]
        [DataRow("pLK12rLK12")]
        [DataRow("something else")]
        public void Update_ShouldRaiseNothing_WhenTheKeyIsOfTheOtherSideOrUnknown(string received)
        {
            // Arrange
            var cdu = CreateConnected("CAPT");

            // Act
            network.Receive(received);
            cdu.Update();
            cdu.Update();

            // Assert
            Assert.IsEmpty(events);
        }

        #endregion

        #region Scripts

        [TestMethod]
        public void FindMappings_ShouldGiveTheCduEveryScript_AndOtherControllersThoseOfTheirHardware()
        {
            // Arrange
            var ofHardware = new List<ScriptMapping> { new() };
            var all = new List<ScriptMapping> { new(), new() };
            var definition = new JoystickDefinition { VendorId = 1, ProductId = 2 };
            var byHardware = new Dictionary<string, List<ScriptMapping>> { ["12"] = ofHardware };

            // Act / Assert
            Assert.AreSame(all, ScriptRunner.FindMappings(Create(), definition, byHardware, all));
            Assert.AreSame(ofHardware, ScriptRunner.FindMappings(null, definition, byHardware, all));
            Assert.IsNull(ScriptRunner.FindMappings(null, new JoystickDefinition { VendorId = 3, ProductId = 4 }, byHardware, all));
        }

        #endregion
    }
}
