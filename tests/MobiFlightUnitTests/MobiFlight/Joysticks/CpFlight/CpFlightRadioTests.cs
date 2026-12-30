using Microsoft.VisualStudio.TestTools.UnitTesting;
using MobiFlight;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MobiFlightUnitTests.MobiFlight.Joysticks.CpFlight
{
    /// <summary>Tests the NAV, COM and ADF radio panels, the transponder, the weather radar and the audio panel chained to a panel, with the shipped device files.</summary>
    [TestClass]
    public class CpFlightRadioTests
    {
        private const string Frequency = "FREQUENCY";

        private CpFlightFakePort port;
        private DateTime currentTime;
        private CpFlightMcp737 panel;
        private List<CpFlightModuleController> connected;
        private List<string> events;

        [TestInitialize]
        public void Setup()
        {
            port = new CpFlightFakePort();
            currentTime = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
            connected = [];
            events = [];

            var device = CpFlightDeviceCatalog.Find("MCP737EL");
            panel = new CpFlightMcp737(CpFlightJoystickDefinitionBuilder.Build(device), new CpFlightEndpoint { Name = "1", Model = device.Model, Port = "COM5" },
                port, () => currentTime, device, knownModules: CpFlightModuleDeviceCatalog.All);
            panel.ModulesConnected += (sender, found) =>
            {
                foreach (var module in found)
                {
                    connected.Add(module);
                    module.OnButtonPressed += (source, e) => events.Add($"{e.Device.Label} {e.Value.ToString(CultureInfo.InvariantCulture)}");
                    module.Connect(IntPtr.Zero);
                }
            };
        }

        private void Step(int ms, params string[] messages)
        {
            currentTime = currentTime.AddMilliseconds(ms);
            if (messages.Length > 0) port.Receive(messages);

            // As the poll timer does: the panel first, then its modules.
            panel.Update();
            connected.ToList().ForEach(module => module.Update());
        }

        private void StartSession(string moduleList)
        {
            Step(35, "KCPF");
            Step(15, "CPMCP737EL117");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485" + moduleList);
            Step(1960, "K038", "K041", "K020", "K018");
            Step(600);
        }

        private void Start(string moduleList)
        {
            panel.Connect(IntPtr.Zero);
            StartSession(moduleList);
            events.Clear();
            port.Written.Clear();
        }

        private CpFlightModuleController Radio(string id) => connected.Single(module => module.ModuleId == id);

        #region Sent by the radio

        [TestMethod]
        public void Update_ShouldGiveTheFrequencyToItsOwnRadio_WhenTheUserSetsIt()
        {
            // Arrange
            Start("NAV1NAV2");

            // Act
            Step(100, "E0035025152");
            Step(100, "E0035226039");

            // Assert
            CollectionAssert.AreEqual(new[] { "NAV1 FREQUENCY 114.2", "NAV2 FREQUENCY 117.97" }, events);
            CollectionAssert.AreEquivalent(new[] { "CPFlight NAV737 NAV1", "CPFlight NAV737 NAV2" }, connected.Select(module => module.Name).ToArray());
        }

        [TestMethod]
        public void Update_ShouldRaiseTheFrequencyAgain_WhenTheUserSetsTheSameOne()
        {
            // Arrange
            Start("NAV1");

            // Act
            Step(100, "E0035025152");
            Step(100, "E0035025152");

            // Assert
            Assert.HasCount(2, events);
        }

        [TestMethod]
        public void Update_ShouldConnectTheRadio_WhenItIsNotListedButSendsItsFrequency()
        {
            // Arrange
            Start(string.Empty);

            // Act
            Step(100, "E0035225152");

            // Assert
            Assert.AreEqual("NAV2", connected.Single().ModuleId);
            CollectionAssert.AreEqual(new[] { "NAV2 FREQUENCY 114.2" }, events);
        }

        [TestMethod]
        public void Update_ShouldGiveTheFullFrequency_WhenAComRadioSendsIt()
        {
            // Arrange
            Start("NAV1COM1COM2");

            // Act
            Step(100, "E0034E208994");
            Step(100, "E03118209511");
            Step(100, "Z00026");

            // Assert
            CollectionAssert.AreEqual(new[] { "COM1 FREQUENCY 123.225", "COM2 FREQUENCY 125.275", "COM2 TEST 0" }, events);
        }

        [TestMethod]
        [DataRow("M_VHF1", 2)]
        [DataRow("", 0)]
        public void Update_ShouldConnectNoComRadio_WhenThePanelDoesNotListIt(string moduleList, int expectedControllers)
        {
            // Arrange
            Start(moduleList);

            // Act: the multi radio sends the same message.
            Step(100, "E0034E208994");

            // Assert
            Assert.HasCount(expectedControllers, connected);
            Assert.IsEmpty(connected.Where(module => module.ModuleId.StartsWith("COM")));
        }

        [TestMethod]
        public void Update_ShouldRaiseNothing_WhenTheNumberIsNoFrequency()
        {
            // Arrange
            Start("NAV1");

            // Act
            Step(100, "E003502" + 0x142A);

            // Assert
            Assert.IsEmpty(events);
        }

        [TestMethod]
        public void Retrigger_ShouldNotRepeatTheFrequency_WhenAConfigStarts()
        {
            // Arrange
            Start("NAV1");
            Step(100, "E0035025152");
            events.Clear();

            // Act
            Radio("NAV1").Retrigger();
            Step(100);

            // Assert
            Assert.IsEmpty(events);
        }

        #endregion

        #region ADF frequency in two messages

        [TestMethod]
        [DataRow("E003562263", "E0034C20562")]
        [DataRow("E0034C20562", "E003562263")]
        public void Update_ShouldRaiseOneEvent_WhenBothAdfMessagesArrive(string first, string second)
        {
            // Arrange
            Start("ADF1ADF2");

            // Act
            Step(100, first);
            var afterFirst = events.Count;
            Step(100, second);
            Step(2000);

            // Assert
            Assert.AreEqual(0, afterFirst);
            CollectionAssert.AreEqual(new[] { "ADF1 FREQUENCY 1232.7" }, events);
        }

        [TestMethod]
        public void Update_ShouldUseThePartFromBefore_WhenOnlyOneAdfMessageArrives()
        {
            // Arrange
            Start("ADF1");
            Step(100, "E003562263", "E0034C20562");
            events.Clear();

            // Act
            Step(100, "E0034C21057");
            Step(400);
            var beforeTheWaitIsOver = events.Count;
            Step(200);

            // Assert
            Assert.AreEqual(0, beforeTheWaitIsOver);
            CollectionAssert.AreEqual(new[] { "ADF1 FREQUENCY 1421.7" }, events);
        }

        [TestMethod]
        public void Update_ShouldUseThePartTheConfigWrote_WhenOnlyOneAdfMessageArrives()
        {
            // Arrange
            Start("ADF1");
            Radio("ADF1").SetLcdDisplay(Frequency, "350.5");
            for (var update = 0; update < 6; update++) Step(300);

            // Act
            Step(100, "E0034C20" + 0x360);
            Step(600);

            // Assert
            CollectionAssert.AreEqual(new[] { "ADF1 FREQUENCY 360.5" }, events);
        }

        [TestMethod]
        public void Update_ShouldRaiseNothing_WhenOneAdfMessageArrivesAndTheOtherPartIsUnknown()
        {
            // Arrange
            Start("ADF1");

            // Act
            Step(100, "E0034C21057");
            Step(2000);

            // Assert
            Assert.IsEmpty(events);
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldSendTheAdfCommandsApartAndTwice_WhenAConfigWritesTheFrequency()
        {
            // Arrange
            Start("ADF2");
            var writtenPerUpdate = new List<int>();

            // Act
            Radio("ADF2").SetLcdDisplay(Frequency, "1129.5");
            for (var update = 0; update < 8; update++)
            {
                var before = port.Written.Count;
                Step(300);
                writtenPerUpdate.Add(port.Written.Count - before);
            }

            // Assert
            CollectionAssert.AreEqual(new[] { "E002D62261", "E002D62261", "E002D420297", "E002D420297" }, port.Written);
            Assert.IsLessThanOrEqualTo(1, writtenPerUpdate.Max());
        }

        [TestMethod]
        public void Update_ShouldDropTheWaitingAdfCommands_WhenTheUserSetsAnotherFrequency()
        {
            // Arrange
            Start("ADF1");
            Radio("ADF1").SetLcdDisplay(Frequency, "350.5");
            Step(20);
            Step(20);
            port.Written.Clear();

            // Act
            Step(20, "E003562263", "E0034C20562");
            for (var update = 0; update < 8; update++) Step(300);

            // Assert
            Assert.IsEmpty(port.Written);
        }

        [TestMethod]
        public void Update_ShouldSwitchTheRadioOnAndOff_WhenTheMessageLooksLikeAValue()
        {
            // Arrange
            Start("ADF1ADF2");

            // Act
            Step(100, "E002FB11");
            Step(100, "E03112211");
            Step(100, "E002FB10");

            // Assert
            CollectionAssert.AreEqual(new[] { "ADF2 POWER 0", "ADF1 POWER 0", "ADF2 POWER 1" }, events);
        }

        #endregion

        #region Weather radar

        // The start of a session as a real panel sent it: the radar is not in the module list, and a knob reports twice.
        private void StartWithRadar()
        {
            panel.Connect(IntPtr.Zero);
            Step(35, "KCPF");
            Step(15, "CPMCP737EL117");
            Step(5500, "CHIAVE0000000");
            Step(50, "MOD485EFI1XPND");
            Step(1960, "K038", "WXR_AN010822", "K041", "WXR_KEYR06", "K020", "WXR_AN020329", "K018", "WXR_KEYR07");
            Step(100, "WXR_AN010607", "WXR_AN030417", "WXR_AN040327");
        }

        [TestMethod]
        public void Update_ShouldGiveTheLastPositionOfEachKnob_WhenTheStartupIsComplete()
        {
            // Arrange
            StartWithRadar();
            var duringStartup = events.Count(text => text.Contains("TILT") || text.Contains("GAIN"));

            // Act
            Step(600);
            Step(20);

            // Assert
            Assert.AreEqual(0, duringStartup);
            CollectionAssert.AreEquivalent(new[] { "TILT L 607", "GAIN L 329", "TILT R 417", "GAIN R 327" },
                events.Where(text => text.Contains("TILT") || text.Contains("GAIN")).ToArray());
        }

        [TestMethod]
        public void Update_ShouldGiveKnobsAndButtonsOfTheRadar_WhenTheUserMovesThem()
        {
            // Arrange
            StartWithRadar();
            Step(600);
            Step(20);
            events.Clear();

            // Act
            Step(100, "WXR_AN010530");
            Step(100, "WXR_KEYP02");
            Step(100, "WXR_KEYR02");
            Step(100, "WXR_KEYP06");

            // Assert
            CollectionAssert.AreEqual(new[] { "TILT L 530", "WX L 0", "WX L 1", "AUTO 0" }, events);
        }

        [TestMethod]
        public void Retrigger_ShouldSendThePositionsOfTheKnobsAgain_WhenAConfigStarts()
        {
            // Arrange
            StartWithRadar();
            Step(600);
            Step(20);
            Step(100, "WXR_AN010530");
            events.Clear();

            // Act
            Radio("WXR2").Retrigger();
            Step(20);

            // Assert
            CollectionAssert.AreEquivalent(new[] { "TILT L 530", "GAIN L 329", "TILT R 417", "GAIN R 327" }, events);
        }

        [TestMethod]
        public void Update_ShouldFinishTheStartup_WhenAKnobNeverStopsReporting()
        {
            // Arrange
            StartWithRadar();

            // Act
            for (var update = 0; update < 8; update++) Step(100, "WXR_AN01060" + update);

            // Assert
            Assert.Contains("TILT L 607", events);
        }

        #endregion

        #region Audio panel

        [TestMethod]
        public void Update_ShouldConnectBothControllers_WhenThePanelListsTheAudioPanel()
        {
            // Act
            Start("ASP1");

            // Assert
            CollectionAssert.AreEqual(new[] { "ASP1", "ASP1-2" }, connected.Select(module => module.ModuleId).ToArray());
            Assert.EndsWith("-ASP1-2", Radio("ASP1-2").Serial);
        }

        [TestMethod]
        public void Update_ShouldConnectBothControllers_WhenAnAudioPanelIsNotListedButSendsAMessage()
        {
            // Arrange
            Start("XPND");

            // Act: a knob of the second controller.
            Step(100, "ASP2AN090331");
            Step(20);

            // Assert
            CollectionAssert.IsSubsetOf(new[] { "ASP2", "ASP2-2" }, connected.Select(module => module.ModuleId).ToArray());
            CollectionAssert.AreEqual(new[] { "VOL NAV 1 ON 0", "VOL NAV 1 331" }, events);
        }

        [TestMethod]
        public void Update_ShouldReleaseTheButtonAndKeepTheVolume_WhenAKnobIsSwitchedOff()
        {
            // Arrange
            Start("ASP1");

            // Act
            Step(100, "ASP1AN010607");
            Step(100, "ASP1AN010328");
            Step(100, "ASP1AN011016");
            Step(100, "ASP1AN010328");

            // Assert
            CollectionAssert.AreEqual(new[] { "VOL VHF 1 ON 0", "VOL VHF 1 607", "VOL VHF 1 328", "VOL VHF 1 ON 1", "VOL VHF 1 ON 0", "VOL VHF 1 328" }, events);
        }

        [TestMethod]
        public void Retrigger_ShouldLeaveOutTheKnobsThatAreOff_WhenAConfigStarts()
        {
            // Arrange
            Start("ASP1");
            Step(100, "ASP1AN010607", "ASP1AN021017", "ASP1AN030100", "ASP1AN031018");
            Step(20);
            events.Clear();

            // Act
            Radio("ASP1").Retrigger();
            Step(20);

            // Assert
            CollectionAssert.AreEqual(new[] { "VOL VHF 1 ON 0", "VOL VHF 1 607" }, events);
        }

        [TestMethod]
        public void SetOutputDeviceState_ShouldSendTheLedOfItsUnit_WhenAConfigSwitchesIt()
        {
            // Arrange
            Start("ASP2");

            // Act
            Radio("ASP2").SetOutputDeviceState("MIC VHF 2 LED", 1);
            Step(20);

            // Assert
            Assert.Contains("E0ASP2LED02ON", port.Written);
        }

        #endregion

        #region CDU and instrument panel

        [TestMethod]
        public void Update_ShouldPressAndReleaseTheKeyOfItsSide_WhenACduSendsIt()
        {
            // Arrange
            Start("CDU1CDU2");
            events.Clear();

            // Act: the two spaces are part of the command.
            Step(100, "pA  1");
            Step(100, "rA  1");
            Step(100, "pLK12");

            // Assert
            CollectionAssert.AreEqual(new[] { "A 0", "A 1", "L1 0" }, events);
        }

        [TestMethod]
        public void Update_ShouldGiveSelectorsAndBothKindsOfKnobs_WhenTheInstrumentPanelSendsThem()
        {
            // Arrange
            Start("MIP1");

            // Act
            Step(100, "MIPCOM5_0");
            Step(100, "V141002");
            Step(100, "MIPAN10512");

            // Assert
            CollectionAssert.AreEqual(new[] { "AUTO BRAKE RTO 0", "N1 INC 0", "N1 2", "N1 INC 1", "NOSE WHEEL 512" }, events);
        }

        [TestMethod]
        public void SetOutputDeviceState_ShouldMakeTheLedBlink_WhenAConfigSendsState2()
        {
            // Arrange
            Start("MIP1");

            // Act
            Radio("MIP1").SetOutputDeviceState("A/P RED F/O LED", 2);
            Step(20);

            // Assert
            Assert.Contains("E0MIPLED13LON", port.Written);
        }

        #endregion

        #region Multi radio, multi-mode NAV radio and trim panel

        [TestMethod]
        public void Update_ShouldGiveEveryFrequency_WhenAMultiRadioSwapsThem()
        {
            // Arrange
            Start("M_VHF1");

            // Act: the same number twice, because the user swapped back.
            Step(100, "E0034E208994", "E0311A209511");
            Step(100, "E0VHF3118000");
            Step(100, "HF1A1234");
            Step(100, "HF1A1234");
            Step(100, "HF2S0567");
            Step(100, "MULTI1ENC0_045");

            // Assert
            CollectionAssert.AreEqual(new[]
            {
                "VHF 1 ACTIVE 123.225", "VHF 1 STANDBY 125.275", "VHF 3 ACTIVE 118000", "HF 1 ACTIVE 1234", "HF 1 ACTIVE 1234", "HF 2 STANDBY 567", "HF SENS 45"
            }, events);
        }

        [TestMethod]
        public void Retrigger_ShouldOnlyRepeatTheKnob_WhenAConfigStarts()
        {
            // Arrange
            Start("M_VHF1");
            Step(100, "HF1A1234", "MULTI1ENC0_045");
            events.Clear();

            // Act
            Radio("M_VHF1-2").Retrigger();
            Step(100);

            // Assert
            CollectionAssert.AreEqual(new[] { "HF SENS 45" }, events);
        }

        [TestMethod]
        public void Update_ShouldConnectBothControllers_WhenAMultiRadioThatIsNotListedSendsAKey()
        {
            // Arrange
            Start("");

            // Act
            Step(100, "MULTI2KEY03");
            Step(20);

            // Assert
            CollectionAssert.AreEqual(new[] { "M_VHF2", "M_VHF2-2" }, connected.Select(module => module.ModuleId).ToArray());
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldWriteTheText_WhenItFitsTheNavWindow()
        {
            // Arrange
            Start("M_NAV1M_NAV2");

            // Act
            Radio("M_NAV2").SetLcdDisplay("LCD STANDBY", "ILS 109.50");
            Radio("M_NAV2").SetLcdDisplay("LCD ACTIVE", "nonsense");
            Step(20);

            // Assert
            Assert.Contains("E0FRQ02SILS 109.50", port.Written);
            Assert.IsEmpty(port.Written.Where(written => written.StartsWith("E0FRQ02A")));
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldWriteTheTrim_WhenThePanelHasOnlyWindows()
        {
            // Arrange
            Start("TRIM");

            // Act
            Radio("TRIM").SetLcdDisplay("LCD AILERON TRIM", "-7");
            Radio("TRIM").SetOutputDeviceState("OFF LABEL", 1);
            Step(20);

            // Assert
            Assert.Contains("E02EB04-007", port.Written);
            Assert.Contains("E02EBX", port.Written);
        }

        #endregion

        #region Transponder

        [TestMethod]
        public void Update_ShouldGiveCodeAndSwitches_WhenTheTransponderSendsThem()
        {
            // Arrange
            Start("XPND");

            // Act
            Step(100, "E00354204608");
            Step(100, "Z00032");
            Step(100, "Z00030");
            Step(100, "Z00038");
            Step(100, "Z00138");

            // Assert
            CollectionAssert.AreEqual(new[] { "TRANSPONDER CODE 1200", "MODE TA/RA 0", "MODE TA/RA 1", "MODE XPNDR 0", "IDENT 0", "IDENT 1" }, events);
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldSendTheCode_WhenAConfigWritesIt()
        {
            // Arrange
            Start("XPND");

            // Act
            Radio("XPND").SetLcdDisplay("CODE", "1280");
            Step(20);
            Radio("XPND").SetLcdDisplay("CODE", "0021");
            Step(20);

            // Assert
            CollectionAssert.AreEqual(new[] { "E00354200033" }, port.Written);
        }

        #endregion

        #region Test button

        [TestMethod]
        public void Update_ShouldHoldTheButton_WhenThePanelReportsThePressAndTheRelease()
        {
            // Arrange
            Start("NAV1");

            // Act
            Step(100, "Z00020");
            Step(2000);
            var whileHeld = events.ToArray();
            Step(100, "Z00021");

            // Assert
            CollectionAssert.AreEqual(new[] { "NAV1 TEST 0" }, whileHeld);
            CollectionAssert.AreEqual(new[] { "NAV1 TEST 0", "NAV1 TEST 1" }, events);
        }

        [TestMethod]
        public void Update_ShouldRaiseNothing_WhenOnlyTheReleaseArrives()
        {
            // Arrange
            Start("NAV1");

            // Act
            Step(100, "Z00021");

            // Assert
            Assert.IsEmpty(events);
        }

        [TestMethod]
        public void Update_ShouldReleaseTheButton_WhenTheSessionStartsAgain()
        {
            // Arrange
            Start("NAV1");
            Step(100, "Z00020");

            // Act
            panel.ResetPanel();
            Step(600);
            StartSession("NAV1");

            // Assert
            CollectionAssert.AreEqual(new[] { "NAV1 TEST 0", "NAV1 TEST 1" }, events);
        }

        #endregion

        #region Written by a config

        [TestMethod]
        public void SetLcdDisplay_ShouldSendTheFrequency_WhenAConfigWritesIt()
        {
            // Arrange
            Start("NAV1NAV2");

            // Act
            Radio("NAV2").SetLcdDisplay(Frequency, "112.52");
            Step(20);

            // Assert
            CollectionAssert.AreEqual(new[] { "E0035224690" }, port.Written);
        }

        [TestMethod]
        public void SetLcdDisplay_ShouldNotWriteTheFrequencyBack_WhenTheSimulatorFollowsAComRadio()
        {
            // Arrange
            Start("COM1");
            Step(100, "E0034E208994");

            // Act
            Radio("COM1").SetLcdDisplay(Frequency, "123.225");
            Step(1000);
            var afterFollowing = port.Written.Count;
            Radio("COM1").SetLcdDisplay(Frequency, "121.250");
            Step(20);

            // Assert
            Assert.AreEqual(0, afterFollowing);
            CollectionAssert.AreEqual(new[] { "E0034E208485" }, port.Written);
        }

        [TestMethod]
        [DataRow("0")]
        [DataRow("---")]
        [DataRow("")]
        public void SetLcdDisplay_ShouldSendNothing_WhenTheValueIsNoFrequency(string value)
        {
            // Arrange
            Start("NAV1");

            // Act
            Radio("NAV1").SetLcdDisplay(Frequency, value);
            Step(20);

            // Assert
            Assert.IsEmpty(port.Written);
        }

        [TestMethod]
        public void Update_ShouldNotWriteTheOldFrequencyBack_WhenTheUserSetsAnother()
        {
            // Arrange
            Start("NAV1");
            var radio = Radio("NAV1");
            radio.SetLcdDisplay(Frequency, "108.00");
            Step(20);
            port.Written.Clear();

            // Act: the config still has the old value for a while, then the simulator follows.
            Step(100, "E0035025152");
            radio.SetLcdDisplay(Frequency, "108.00");
            Step(1000);
            radio.SetLcdDisplay(Frequency, "114.20");
            Step(1000);

            // Assert: the panel shows 114.20 already.
            Assert.IsEmpty(port.Written);

            // Act: the simulator changes the frequency by itself.
            radio.SetLcdDisplay(Frequency, "110.30");
            Step(20);

            // Assert
            CollectionAssert.AreEqual(new[] { "E0035024144" }, port.Written);
        }

        [TestMethod]
        public void Definition_ShouldOfferTheFrequencyAsADisplay_WhenAConfigIsMade()
        {
            // Act
            var definition = CpFlightJoystickDefinitionBuilder.Build(CpFlightModuleDeviceCatalog.All.Single(module => module.Module.Id == "NAV1").Device);
            var display = definition.Outputs.Single();

            // Assert
            Assert.AreEqual((Frequency, "LcdDisplay", "NAV1 FREQUENCY", (byte)6), (display.Id, display.Type, display.Label, display.Cols));
        }

        #endregion
    }
}
