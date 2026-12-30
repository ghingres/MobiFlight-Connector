using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// Owns the link to one CPFlight panel: the transport (serial port or TCP/IP), the <see cref="CpFlightSession"/> on top
    /// of it, and everything that keeps that link alive. It starts the session, opens a TCP/IP connection in the
    /// background so a slow panel never blocks the polling thread, retries a failed connection every few seconds and
    /// logs a repeating failure only once. It knows nothing about buttons, LEDs or displays: the controllers that sit
    /// on top of the link subscribe to its events and send commands through <see cref="Send"/>.
    /// <para>
    /// Not thread safe. The adapter calls every member with its own lock held (the session raises its events from
    /// inside <see cref="Poll"/>, so they arrive under that lock too).
    /// </para>
    /// </summary>
    internal sealed class CpFlightConnection
    {
        /// <summary>How long to wait before a failed connection is tried again.</summary>
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

        /// <summary>How long a reset waits before the session starts again, so the port is released first.</summary>
        private static readonly TimeSpan ResetPause = TimeSpan.FromMilliseconds(500);

        private readonly string name;
        private readonly CpFlightEndpoint endpoint;
        private readonly CpFlightDeviceDescription device;
        private readonly ICpFlightTransport transport;
        private readonly CpFlightSession session;
        private readonly Func<DateTime> now;

        // Problems that were already reported once, so a repeating condition is logged a single time.
        private readonly HashSet<string> warned = [];

        // A TCP/IP connection is made in the background, so a slow or unreachable panel never blocks the polling thread.
        // Null while no connection attempt is running.
        private Task pendingOpen;

        private DateTime nextAttempt = DateTime.MinValue;
        private string lastFailure = string.Empty;

        /// <summary>Raised right after the session was started (the panel is not ready yet). Outputs restart from a clean slate here.</summary>
        public event EventHandler Started;

        /// <summary>Raised when the panel finished its start-up and accepts commands.</summary>
        public event EventHandler Ready;

        /// <summary>The panel listed its chained modules (see <see cref="ReportedModules"/>). Raised before the first switch position arrives.</summary>
        public event EventHandler ModulesReported;

        /// <summary>A key (button or switch position) was reported by the panel.</summary>
        public event EventHandler<CpFlightKeyEventArgs> KeyReceived;

        /// <summary>A display value was reported by the panel (a knob was turned).</summary>
        public event EventHandler<CpFlightValueEventArgs> ValueReceived;

        /// <summary>The panel reported the position of every switch (after start-up or a restore).</summary>
        public event EventHandler<CpFlightStateDumpEventArgs> StateDump;

        /// <summary>The panel reported a value at an FSUIPC style offset (radio panels).</summary>
        public event EventHandler<CpFlightOffsetValueEventArgs> OffsetValueReceived;

        /// <param name="name">The controller name, used to prefix every log line.</param>
        /// <param name="endpoint">Where the panel is (serial port or TCP/IP address).</param>
        /// <param name="device">The device description of the model the user picked.</param>
        /// <param name="transport">The serial port or TCP/IP connection to the panel.</param>
        /// <param name="now">The clock, replaced by a fake one in tests.</param>
        /// <param name="findModuleKey">Finds a key of a chained module by its command; see <see cref="CpFlightSession"/>. Null when no modules are driven.</param>
        /// <param name="findModuleKnob">Finds the position knob of a chained module that sent a message; see <see cref="CpFlightSession"/>.</param>
        /// <param name="findModuleTextValue">Finds the plain number a chained module sent; see <see cref="CpFlightSession"/>.</param>
        public CpFlightConnection(string name, CpFlightEndpoint endpoint, CpFlightDeviceDescription device,
            ICpFlightTransport transport, Func<DateTime> now, Func<string, CpFlightKeyInfo> findModuleKey = null,
            Func<string, CpFlightEncoderInfo> findModuleKnob = null, Func<string, CpFlightValueInfo> findModuleTextValue = null)
        {
            ArgumentNullException.ThrowIfNull(endpoint);
            ArgumentNullException.ThrowIfNull(device);

            this.name = name;
            this.endpoint = endpoint;
            this.device = device;
            this.transport = transport;
            this.now = now;

            session = new CpFlightSession(transport, now, device: device, findModuleKey: findModuleKey, findModuleKnob: findModuleKnob,
                findModuleTextValue: findModuleTextValue);
            session.ModulesReported += (sender, e) => ModulesReported?.Invoke(this, e);
            session.Ready += OnSessionReady;
            session.Failed += OnSessionFailed;
            session.KeyReceived += (sender, e) => KeyReceived?.Invoke(this, e);
            session.ValueReceived += (sender, e) => ValueReceived?.Invoke(this, e);
            session.StateDump += (sender, e) => StateDump?.Invoke(this, e);
            session.OffsetValueReceived += (sender, e) => OffsetValueReceived?.Invoke(this, e);
            session.Diagnostic += (sender, text) =>
            {
                Log.Instance.log($"{this.name} ({this.endpoint.ConnectionText}): {text}", LogSeverity.Info);
                CaptureInfo(text);
            };
            session.HandlerFault += (sender, text) => Log.Instance.log($"{this.name} ({this.endpoint.ConnectionText}): {text}", LogSeverity.Error);
            session.MessageReceived += (sender, text) => Log.Instance.log($"{this.name} ({this.endpoint.ConnectionText}) received {text}", LogSeverity.Debug);
        }

        /// <summary>True when the panel is ready and accepts commands.</summary>
        public bool IsReady => session.State == CpFlightSessionState.Ready;

        /// <summary>The modules the panel listed at its last start; empty before that and for a panel on its own.</summary>
        public CpFlightModuleList ReportedModules => session.Info.ModuleList;

        /// <summary>The capture file writer of this panel, or null when the panel is not being captured.</summary>
        public CpFlightCaptureWriter Capture => (transport as ICpFlightCaptureSource)?.Capture;

        /// <summary>Sends one command to the panel. Returns false when it could not be sent, for example while the panel is not ready.</summary>
        public bool Send(string command) => session.Send(command);

        /// <summary>Reads what the panel sent and lets the session act on it. Does nothing while the session is not running.</summary>
        public void Poll()
        {
            if (session.State is CpFlightSessionState.Starting or CpFlightSessionState.Ready)
            {
                session.Poll();
            }
        }

        /// <summary>Starts the session again once the retry delay of an earlier failure has passed. Called on every update.</summary>
        public void EnsureStarted()
        {
            if (session.State is CpFlightSessionState.Starting or CpFlightSessionState.Ready) return;
            if (now() < nextAttempt) return;

            Start();
        }

        /// <summary>
        /// Starts the session. A failure is logged and the next attempt is scheduled; it is never thrown, because the
        /// panel may simply be switched off or unplugged right now.
        /// </summary>
        public void Start()
        {
            if (session.State is CpFlightSessionState.Starting or CpFlightSessionState.Ready) return;

            // A TCP/IP connection takes seconds when the panel is off or the address is wrong. Open it in the background and
            // start the session on a later poll, when the connection is ready.
            if (transport is ICpFlightAsyncOpen asyncOpen && !TryFinishBackgroundOpen(asyncOpen)) return;

            try
            {
                session.Start();
                Started?.Invoke(this, EventArgs.Empty);
                Log.Instance.log($"{name}: connecting to {endpoint.ConnectionText}.", LogSeverity.Debug);
            }
            catch (UnauthorizedAccessException)
            {
                LogFailure($"Cannot open {endpoint.ConnectionText}: another program is using the port (for example CPFlight's FS_COM).");
                nextAttempt = now() + RetryDelay;
            }
            catch (Exception ex)
            {
                LogFailure($"Cannot open {endpoint.ConnectionText}: {ex.Message}");
                nextAttempt = now() + RetryDelay;
            }
        }

        /// <summary>
        /// Resets the panel on the owner's request: ends the session (K999, which switches off every LED the firmware does
        /// not drive itself) and lets the normal start-up run again after a short pause. The outputs the config wants are
        /// sent again once the panel is ready, as after any connect. Other panels and the MobiFlight session are not
        /// touched. A failure is logged and never thrown.
        /// </summary>
        public void Reset()
        {
            Log.Instance.log($"{name}: the panel is reset on the user's request.", LogSeverity.Info);
            CaptureInfo("Reset requested by the user.");

            // A TCP/IP connect that is still running is abandoned: pick up its error so it stays out of the unobserved
            // task exceptions, and start a new one after the pause.
            pendingOpen?.ContinueWith(
                finished => { _ = finished.Exception; },
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            pendingOpen = null;

            try
            {
                session.Stop();
            }
            catch (Exception ex)
            {
                Log.Instance.log($"{name}: ending the session for the reset failed ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Warn);
            }

            lastFailure = string.Empty;
            nextAttempt = now() + ResetPause;
        }

        /// <summary>Writes a note to the capture file when this panel is being captured; does nothing otherwise.</summary>
        public void NoteInCapture(string text) => CaptureInfo(text);

        /// <summary>
        /// Closes the connection. A failure while closing is logged and never thrown, so the caller can go on releasing
        /// the controller.
        /// </summary>
        public void Shutdown()
        {
            // A TCP/IP connect that is still running ends in an error once the transport is disposed. Nobody reads
            // that task any more, so its error is picked up here to keep it out of the unobserved task exceptions.
            pendingOpen?.ContinueWith(
                finished => { _ = finished.Exception; },
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            pendingOpen = null;

            try
            {
                session.Dispose();
            }
            catch (Exception ex)
            {
                // Shutdown must go on: the base class still has to release the controller.
                Log.Instance.log($"{name}: closing the connection to {endpoint.ConnectionText} failed ({ex.GetType().Name}: {ex.Message}).", LogSeverity.Warn);
            }
        }

        /// <summary>
        /// Drives the background connection of a TCP/IP transport. Returns true when the connection is ready and the
        /// session can start; false while it is still connecting or after it failed (the retry is then scheduled).
        /// </summary>
        private bool TryFinishBackgroundOpen(ICpFlightAsyncOpen asyncOpen)
        {
            if (pendingOpen is null)
            {
                Log.Instance.log($"{name}: connecting to {endpoint.ConnectionText} (timeout {endpoint.ConnectTimeoutSeconds} s).", LogSeverity.Debug);
                pendingOpen = asyncOpen.OpenAsync();
                return false;
            }

            if (!pendingOpen.IsCompleted) return false;

            var finished = pendingOpen;
            pendingOpen = null;

            if (finished.IsFaulted)
            {
                var error = finished.Exception?.GetBaseException();
                var stage = error is CpFlightConnectException connectError ? $"{connectError.Stage} stage: " : string.Empty;
                LogFailure($"Cannot connect to {endpoint.ConnectionText} ({stage}{error?.Message}).");
                nextAttempt = now() + RetryDelay;
                return false;
            }

            return true;
        }

        private void OnSessionReady(object sender, EventArgs e)
        {
            lastFailure = string.Empty;
            var info = session.Info;
            Log.Instance.log($"{name} ready on {endpoint.ConnectionText} (model {info.Model}, firmware {info.Firmware}).", LogSeverity.Info);
            CaptureInfo(DescribeForCapture(info));
            WarnWhenModelDiffers(info.Model);
            if (!string.IsNullOrEmpty(info.Modules))
            {
                Log.Instance.log($"{name} reports connected modules: {info.Modules}.", LogSeverity.Info);
            }

            Ready?.Invoke(this, EventArgs.Empty);
        }

        // The user picks the model in the CPFlight panels dialog, but the panel itself says what it is. The controller (its
        // name, serial and inputs) was created from the model the user picked and cannot change while MobiFlight runs, so a
        // difference is reported once and the panel keeps working with the picked model. The commands of the MCP737 models
        // are the same; the device files differ in their descriptions.
        private void WarnWhenModelDiffers(string reportedModel)
        {
            if (string.IsNullOrEmpty(reportedModel) || reportedModel == device.Model) return;
            if (!warned.Add("model " + reportedModel)) return;

            var knownText = CpFlightDeviceCatalog.Find(reportedModel) is not null
                ? $"Select {reportedModel} in the CPFlight panels dialog to match it."
                : $"There is no device description for {reportedModel}; please report this model name so it can be added.";
            Log.Instance.log(
                $"{name} ({endpoint.ConnectionText}): the panel reports model {reportedModel}, but it is set up as {device.Model}. " +
                $"It keeps working as {device.Model}. {knownText}",
                LogSeverity.Warn);
        }

        private void OnSessionFailed(object sender, EventArgs e)
        {
            // The reason is left out of the capture: it can name an address. The MobiFlight log has it.
            CaptureInfo("The session failed.");
            LogFailure($"{endpoint.ConnectionText}: {session.FailureReason}");
            nextAttempt = now() + RetryDelay;
        }

        /// <summary>Writes a line to the capture file when this panel is being captured; does nothing otherwise.</summary>
        private void CaptureInfo(string text)
        {
            if (transport is ICpFlightCaptureSource source) source.Capture.Info(text);
        }

        // What the program learned about the panel, for the capture file. The serial number is not part of it.
        private static string DescribeForCapture(CpFlightDeviceInfo info)
        {
            var modules = info.ModuleList;
            var unknown = modules.UnknownIds.Count > 0 ? $"; unknown ids: {string.Join(" ", modules.UnknownIds)}" : string.Empty;
            var moduleText = modules.IsEmpty
                ? "none"
                : string.Join(" ", modules.Modules.Select(module => module.Id)) + unknown;

            return $"Panel ready: model {info.Model}, firmware {info.Firmware}, modules: {moduleText}.";
        }

        // The same failure repeats every few seconds while the panel is unplugged: log it once.
        private void LogFailure(string text)
        {
            if (text == lastFailure) return;

            lastFailure = text;
            Log.Instance.log($"{name}: {text} Will retry.", LogSeverity.Warn);
        }
    }
}
