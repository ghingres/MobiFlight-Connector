using MobiFlight.Joysticks.Cdu;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using MobiFlightWwFcu;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// The Ethernet CDU of CPFlight (CDU737PRO). It shows the pages that MobiFlight's aircraft scripts send to every CDU, its
    /// lamps are normal outputs, and its keys are normal buttons. All texts on the connection come from the device file.
    /// <para>
    /// The pages arrive on the thread of the web socket. They are only stored there; the next <see cref="Joystick.Update"/>
    /// sends what differs from the screen, so a script that is faster than the connection cannot queue up old pages.
    /// </para>
    /// </summary>
    internal class CpFlightCdu737Pro : CpFlightController, ICduDataConsumer, ICpFlightPanel
    {
        /// <summary>The most different texts of the CDU that are not keys that are written to the log.</summary>
        private const int MaxUnknownTextsLogged = 20;

        /// <summary>A text with this word carries the serial number of the device, which must not get into the log.</summary>
        private const string SerialMarker = "CHIAVE";

        private readonly CpFlightEndpoint endpoint;
        private readonly CpFlightCduConnection connection;
        private readonly ICduWebsocketHub hub;
        private readonly CpFlightCduInfo cdu;
        private readonly CpFlightCduFrameBuilder frames;
        private readonly CpFlightCduKeyDecoder decoder;

        // The page the screen should show, and whether it was not compared with the screen yet. Only touched with the gate held.
        private CpFlightCduPage page = CpFlightCduPage.Blank;
        private bool pageIsNew = true;

        // What the CDU was sent last: a message for each area, and the one of the lamps. Empty after a new connection.
        private readonly Dictionary<CpFlightCduArea, string> sentAreas = [];
        private string sentLamps;
        private bool connectMessagesSent;

        private readonly HashSet<string> reported = [];
        private string lastUnknownText = string.Empty;
        private bool serialSeen;
        private bool registered;

        public CpFlightEndpoint Endpoint => endpoint;

        /// <param name="definition">The joystick definition of the side.</param>
        /// <param name="endpoint">The entry of the user's settings.</param>
        /// <param name="device">The device description of the side.</param>
        /// <param name="hub">Gives this controller the pages for its side.</param>
        public CpFlightCdu737Pro(JoystickDefinition definition, CpFlightEndpoint endpoint, CpFlightDeviceDescription device, ICduWebsocketHub hub)
            : this(definition, endpoint, device, hub, CpFlightTransportFactory.Create(definition, endpoint), () => DateTime.UtcNow, CpFlightDeviceCatalog.FindSides(endpoint.Model))
        {
        }

        // Testing seam: tests supply a fake connection and clock, and the descriptions of all sides.
        internal CpFlightCdu737Pro(JoystickDefinition definition, CpFlightEndpoint endpoint, CpFlightDeviceDescription device, ICduWebsocketHub hub,
            ICpFlightTransport transport, Func<DateTime> now, IEnumerable<CpFlightDeviceDescription> allSides)
            : this(definition, endpoint, device, hub, now, allSides, new CpFlightCduConnection(NameOf(definition, device), endpoint, transport, now))
        {
        }

        private CpFlightCdu737Pro(JoystickDefinition definition, CpFlightEndpoint endpoint, CpFlightDeviceDescription device, ICduWebsocketHub hub,
            Func<DateTime> now, IEnumerable<CpFlightDeviceDescription> allSides, CpFlightCduConnection connection)
            : base(definition, NameOf(definition, device), endpoint.ControllerSerial, endpoint.ConnectionText, device, connection, new Lock(), now)
        {
            ArgumentNullException.ThrowIfNull(hub);

            this.endpoint = endpoint;
            this.connection = connection;
            this.hub = hub;
            cdu = device.Cdu ?? throw new ArgumentException($"The device file of {device.Model} has no Screen.", nameof(device));

            frames = new CpFlightCduFrameBuilder(cdu);
            frames.UnknownFound += (sender, text) => Log.Instance.log($"{Name}: {text}", LogSeverity.Info);

            // The keys of the other side are looked for as well, so a CDU that is set to the wrong side can be recognised.
            var commands = allSides.Append(device).SelectMany(side => side.Keys)
                .SelectMany(key => new[] { key.Command, key.ReleaseCommand }).Where(command => command is not null);
            decoder = new CpFlightCduKeyDecoder(commands, cdu.Messages.IgnoreReceived);

            // Raised before Ready, so the base class finds everything marked as not sent.
            connection.Started += (sender, e) => ForgetWhatWasSent();
            connection.Received += OnReceived;

            // Only fails when the constant is broken, and then the screen starts empty.
            ShowPage(WinCtrlConstants.InitialDisplayJson, "the start page");
        }

        private static string NameOf(JoystickDefinition definition, CpFlightDeviceDescription device)
            => definition?.InstanceName ?? device?.Joystick?.InstanceName ?? device?.Model;

        public override void Connect(IntPtr handle)
        {
            lock (gate)
            {
                EnumerateOnce();
                connection.EnsureStarted();
            }

            // Outside the lock: the hub has a lock of its own and calls OnCduData.
            if (registered) return;

            hub.Register(cdu.Side.PageFeed, this);
            registered = true;
        }

        protected override void PollPanel()
        {
            connection.EnsureStarted();
            connection.Poll();
        }

        public void OnCduData(string json) => ShowPage(json, $"a page on {cdu.Side.PageFeed}");

        /// <summary>The CDU has its own font, which cannot be changed over the network.</summary>
        public void OnCduFont(string json)
        {
        }

        public override void ShowUserMessage(int messageCode, params string[] parameters)
        {
            try
            {
                ShowPage(CduUserMessageFormatter.Format(messageCode, parameters), "a message of MobiFlight");
            }
            catch (Exception ex)
            {
                Log.Instance.log($"{Name}: message {messageCode} cannot be shown ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Error);
            }
        }

        // Keeps a page for the next update. Called from any thread.
        private void ShowPage(string json, string what)
        {
            if (!CpFlightCduPage.TryParse(json, out var parsed, out var error))
            {
                lock (gate)
                {
                    if (!reported.Add("page " + error)) return;
                }

                Log.Instance.log($"{Name} ignores {what}: {error}", LogSeverity.Warn);
                return;
            }

            lock (gate)
            {
                page = parsed;
                pageIsNew = true;
            }
        }

        // The lamps are sent together, so a change is only noted here and sent by the next flush.
        protected override void OnSetOutputDeviceState(string name, byte state)
        {
            lock (gate)
            {
                var light = Lights.FirstOrDefault(candidate => candidate.Label == name || candidate.Name == name);
                if (light is null)
                {
                    Log.Instance.log($"{Name}: unknown output '{name}'.", LogSeverity.Debug);
                    return;
                }

                light.State = state;
                RequiresOutputUpdate = true;
            }
        }

        // Sends what differs from what the CDU was sent last. Called with the gate held, on every update.
        protected override void FlushOutputs()
        {
            if (!connection.IsReady) return;

            if (!connectMessagesSent)
            {
                if (!frames.BuildConnectMessages().All(connection.Send)) return;
                connectMessagesSent = true;
            }

            if (!FlushPage() || !FlushLamps()) return;

            RequiresOutputUpdate = false;
        }

        private bool FlushPage()
        {
            if (!pageIsNew) return true;

            foreach (var area in cdu.Screen.Areas)
            {
                var message = frames.BuildArea(area, page);
                if (sentAreas.TryGetValue(area, out var sent) && sent == message) continue;
                if (!connection.Send(message)) return false;

                sentAreas[area] = message;
            }

            pageIsNew = false;
            return true;
        }

        private bool FlushLamps()
        {
            var message = frames.BuildLamps(lamp => Lights.Find(light => light.Name == lamp.Id) is { State: not 0 });
            if (message == sentLamps) return true;
            if (!connection.Send(message)) return false;

            sentLamps = message;
            return true;
        }

        private void ForgetWhatWasSent()
        {
            connectMessagesSent = false;
            sentAreas.Clear();
            sentLamps = null;
            pageIsNew = true;
            decoder.Reset();
        }

        // Called while the connection is polled, so the gate is held.
        private void OnReceived(byte[] data, int count)
        {
            foreach (var received in decoder.Decode(data, count))
            {
                if (!received.IsKey)
                {
                    ReportUnknown(received.Text);
                }
                else if (device.FindKey(received.Text) is not null)
                {
                    inputs.OnKeyReceived(this, new CpFlightKeyEventArgs(received.Text));
                }
                else if (reported.Add("other side"))
                {
                    Log.Instance.log(
                        $"{Name}: the CDU sends the keys of another side ('{received.Text}'), so they are ignored. " +
                        $"It is set up as {cdu.Side.Label} in MobiFlight: set the same side in the menu of the CDU, or change it in the CPFlight panels dialog.",
                        LogSeverity.Warn);
                }
            }
        }

        // What the CDU sends besides keys is not documented, so each text is logged once. After a text with the serial number
        // nothing is logged any more, because the number may still follow in pieces.
        private void ReportUnknown(string text)
        {
            lastUnknownText += text;
            serialSeen |= lastUnknownText.Contains(SerialMarker, StringComparison.OrdinalIgnoreCase);
            if (lastUnknownText.Length > SerialMarker.Length) lastUnknownText = lastUnknownText[^SerialMarker.Length..];
            if (serialSeen || reported.Count(entry => entry.StartsWith("text ", StringComparison.Ordinal)) >= MaxUnknownTextsLogged) return;
            if (!reported.Add("text " + text)) return;

            var printable = string.Concat(text.Select(character => character is >= ' ' and <= '~' ? character.ToString() : $"<{(int)character:X2}>"));
            Log.Instance.log($"{Name}: the CDU sent a text that is no known key: '{printable}'.", LogSeverity.Info);
        }

        public CpFlightCaptureState GetCaptureState()
        {
            var capture = connection.Capture;
            return capture is null
                ? null
                : new CpFlightCaptureState(endpoint.Model, endpoint.Name, capture.IsActive, System.IO.Path.GetFileName(capture.FilePath));
        }

        public bool AddCaptureMark(string text)
        {
            var capture = connection.Capture;
            if (capture is null || !capture.IsActive) return false;

            capture.Mark(text);
            return true;
        }

        /// <summary>Makes the connection again; the page and the lamps are then sent once more.</summary>
        public void ResetPanel()
        {
            lock (gate)
            {
                if (shutdown) return;

                connection.Reset();
            }
        }

        public override void Shutdown()
        {
            if (registered)
            {
                hub.Unregister(cdu.Side.PageFeed, this);
                registered = false;
            }

            lock (gate)
            {
                // Leave a dark screen, not a page that looks alive. Best effort: a lost connection is no reason to wait.
                page = CpFlightCduPage.Blank;
                pageIsNew = true;
                Lights.ForEach(light => light.State = 0);
                FlushOutputs();

                shutdown = true;
                connection.Shutdown();
            }

            base.Shutdown();
        }
    }
}
