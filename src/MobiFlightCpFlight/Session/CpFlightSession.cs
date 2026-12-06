using System;
using System.Collections.Generic;
using System.Linq;
using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Session
{
    public enum CpFlightSessionState
    {
        Closed,
        Starting,   // Q001 sent, waiting for identity, manifest and the first state-dump message
        Ready,      // outputs accepted; keys and knobs are user actions (apart from state dumps)
        Failed      // no valid answer from the port, or the port was lost
    }

    public enum CpFlightDumpKind
    {
        None,
        Startup,    // switch positions after power-up; its V message is not a display value
        Restore     // sent by the panel after L0195 (battery on); its V message is a knob turned while dark
    }

    public sealed class CpFlightDeviceInfo
    {
        public string Model { get; internal set; } = string.Empty;
        public string Firmware { get; internal set; } = string.Empty;
        /// <summary>CHIAVE serial number. Do not log in full, do not commit to the repository.</summary>
        public string SerialNumber { get; internal set; } = string.Empty;
        /// <summary>Text after MOD485 (module list of a PRO chain; empty for a stand-alone EL).</summary>
        public string Modules { get; internal set; } = string.Empty;
    }

    public sealed class CpFlightKeyEventArgs : EventArgs
    {
        public int KeyId { get; }
        public CpFlightKeyEventArgs(int keyId) { KeyId = keyId; }
    }

    public sealed class CpFlightValueEventArgs : EventArgs
    {
        public int DisplayIndex { get; }
        /// <summary>The knob's absolute value; Mach arrives as 0.78.</summary>
        public double Value { get; }
        public CpFlightValueEventArgs(int displayIndex, double value) { DisplayIndex = displayIndex; Value = value; }
    }

    public sealed class CpFlightStateDumpEventArgs : EventArgs
    {
        public CpFlightDumpKind Kind { get; }
        /// <summary>The switch key ids (17/18, 19/20, 37/38, 40/41) reported by the dump. A switch missing here was not reported.</summary>
        public IReadOnlyCollection<int> SwitchKeys { get; }
        public CpFlightStateDumpEventArgs(CpFlightDumpKind kind, IReadOnlyCollection<int> switchKeys) { Kind = kind; SwitchKeys = switchKeys; }
    }

    /// <summary>
    /// One conversation with an MCP737EL, driven by <see cref="Poll"/> (called every ~20 ms by the owner); there are no
    /// threads or timers in here, so tests supply a fake transport and clock. All rules were confirmed on firmware 116:
    /// - Q001 is sent once the panel has answered; it is resent every 250 ms only while no byte has arrived.
    /// - A panel left in an old session (crash, USB replug) answers with the stale marker or too early; the session sends
    ///   K999 and repeats Q001 until the panel answers (about 2.4 s later).
    /// - The panel is ready at its first state-dump message; commands sent earlier are dropped, so Send refuses them.
    /// - Switch messages during a state dump are state, not user actions. The startup dump's V message is ignored.
    /// - L0195 (battery on) makes the panel send a restore dump after 0.5 to 0.8 s: four switches, preceded by a V message
    ///   when a knob was turned while dark.
    /// </summary>
    public sealed class CpFlightSession : IDisposable
    {
        /// <summary>No byte at all after Q001: not a CPFlight panel, or the port is owned by another program.</summary>
        public static readonly TimeSpan IdentityTimeout = TimeSpan.FromSeconds(5);
        /// <summary>After K999 the panel needs about 2.4 s before it answers.</summary>
        public static readonly TimeSpan RecoveryTimeout = TimeSpan.FromSeconds(8);
        public static readonly TimeSpan Q001RetryInterval = TimeSpan.FromMilliseconds(250);
        /// <summary>A fresh start sends CHIAVE about 5.5 s after Q001; a stale session sends it within 100 ms.</summary>
        public static readonly TimeSpan StaleChiaveWindow = TimeSpan.FromSeconds(1);
        /// <summary>MOD485 arrives about 5.6 s after the Q001 that was answered.</summary>
        public static readonly TimeSpan ManifestTimeout = TimeSpan.FromSeconds(10);
        /// <summary>Bytes of the old session still in flight after K999 are dropped for this long.</summary>
        public static readonly TimeSpan RecoveryDiscard = TimeSpan.FromMilliseconds(400);
        /// <summary>The startup dump ends after this much silence (its messages are about 32 ms apart).</summary>
        public static readonly TimeSpan StartupDumpQuiet = TimeSpan.FromMilliseconds(500);
        /// <summary>The restore dump starts 0.5 to 0.8 s after L0195 and is complete by 0.8 s; allow more.</summary>
        public static readonly TimeSpan RestoreTimeout = TimeSpan.FromMilliseconds(1500);
        /// <summary>MOD485 seen but no state-dump message ever arrived.</summary>
        public static readonly TimeSpan DumpWaitTimeout = TimeSpan.FromSeconds(5);
        public const int MaxRecoveries = 2;

        private readonly ICpFlightTransport _transport;
        private readonly Func<DateTime> _now;
        private readonly bool _resendQ001;
        private readonly CpFlightFrameDecoder _decoder = new CpFlightFrameDecoder();
        private readonly byte[] _readBuffer = new byte[256];
        private readonly HashSet<int> _dumpKeys = new HashSet<int>();
        // The panel description that says which keys are switch positions; null while probing an unknown port.
        private readonly CpFlightDeviceDescription _device;

        private DateTime _phaseStart;
        private DateTime _lastQ001;
        private DateTime _manifestAt;
        private DateTime _dumpStartedAt;
        private DateTime _dumpLastRx;
        private DateTime? _discardUntil;
        private bool _anyByte;
        private bool _recovering;
        private bool _helloSeen;
        private bool _manifestSeen;
        private int _recoveries;
        private CpFlightDumpKind _dumpKind = CpFlightDumpKind.None;

        public CpFlightSessionState State { get; private set; } = CpFlightSessionState.Closed;
        public CpFlightDeviceInfo Info { get; } = new CpFlightDeviceInfo();
        public string FailureReason { get; private set; } = string.Empty;

        /// <summary>How often the stale-session recovery ran in the current start.</summary>
        public int Recoveries => _recoveries;

        public event EventHandler Ready;
        public event EventHandler Failed;
        /// <summary>A key message outside a state dump. Momentary buttons arrive when released.</summary>
        public event EventHandler<CpFlightKeyEventArgs> KeyReceived;
        /// <summary>A knob turned (absolute value). The startup dump's V message is never reported.</summary>
        public event EventHandler<CpFlightValueEventArgs> ValueReceived;
        /// <summary>A state dump is complete (startup or battery restore).</summary>
        public event EventHandler<CpFlightStateDumpEventArgs> StateDump;
        /// <summary>Raw message text for diagnostics. The CHIAVE serial number is masked.</summary>
        public event EventHandler<string> MessageReceived;
        /// <summary>Notable decisions (stale session recovery), for the owner's log.</summary>
        public event EventHandler<string> Diagnostic;

        /// <param name="resendQ001">
        /// Resend Q001 every 250 ms while no byte has arrived (the panel drops it for 2.4 s after a reset). Switch off to
        /// probe an unknown device with a single Q001.
        /// </param>
        /// <param name="device">
        /// The keys of the panel being driven; the session needs it to tell switch positions from momentary keys.
        /// Leave it null when probing a port whose model is not known yet: no key is then treated as a switch.
        /// </param>
        public CpFlightSession(ICpFlightTransport transport, Func<DateTime> now = null, bool resendQ001 = true,
            CpFlightDeviceDescription device = null)
        {
            ArgumentNullException.ThrowIfNull(transport);
            _transport = transport;
            _device = device;
            _now = now ?? (() => DateTime.UtcNow);
            _resendQ001 = resendQ001;
        }

        /// <summary>Opens the port and sends Q001. Throws if the port cannot be opened (UnauthorizedAccessException when it is in use).</summary>
        public void Start()
        {
            if (State == CpFlightSessionState.Starting || State == CpFlightSessionState.Ready)
                throw new InvalidOperationException("Session already started");

            _decoder.Reset();
            _dumpKeys.Clear();
            _dumpKind = CpFlightDumpKind.None;
            ResetIdentity();
            _recoveries = 0;
            _recovering = false;
            _discardUntil = null;
            _anyByte = false;
            FailureReason = string.Empty;

            _transport.Open();
            _phaseStart = _lastQ001 = _now();
            State = CpFlightSessionState.Starting;
            WriteControl(Mcp737elProtocol.QueryCommand);
        }

        /// <summary>Reads whatever has arrived and advances the startup and dump state machines.</summary>
        public void Poll()
        {
            if (State != CpFlightSessionState.Starting && State != CpFlightSessionState.Ready) return;

            if (!_transport.IsOpen)
            {
                Fail("The serial port closed (USB cable unplugged?).");
                return;
            }

            try
            {
                ReadAvailable();
            }
            catch (Exception ex)
            {
                Fail("Read failed: " + ex.Message);
                return;
            }

            if (State == CpFlightSessionState.Starting) CheckStartup();
            if (State == CpFlightSessionState.Ready) CheckDump();
        }

        public bool SendLed(CpFlightLedAction action, int ledId)
            => Send(Mcp737elProtocol.Led(action, ledId));

        public bool SendDisplay(int index, string payload)
            => Send(Mcp737elProtocol.Display(index, payload));

        /// <summary>Sends a command. Returns false before Ready, because the panel would drop it.</summary>
        public bool Send(string command)
        {
            if (State != CpFlightSessionState.Ready) return false;

            try
            {
                _transport.Write(Mcp737elProtocol.CommandToWire(command));
            }
            catch (Exception ex)
            {
                Fail("Write failed: " + ex.Message);
                return false;
            }

            TrackBatteryCommand(command);
            return true;
        }

        /// <summary>Resets the panel with K999 (if it was talking to us) and closes the port.</summary>
        public void Stop()
        {
            if (State == CpFlightSessionState.Ready || State == CpFlightSessionState.Starting)
            {
                try
                {
                    _transport.Write(Mcp737elProtocol.ControlToWire(Mcp737elProtocol.EndCommand));
                }
                catch (Exception)
                {
                    // unplugged: the panel keeps its old session, which the next start recovers from
                }
            }

            _transport.Close();
            State = CpFlightSessionState.Closed;
        }

        public void Dispose()
        {
            if (State != CpFlightSessionState.Closed) Stop();
            _transport.Dispose();
        }

        private void ReadAvailable()
        {
            int count;
            while ((count = _transport.Read(_readBuffer)) > 0)
            {
                var now = _now();
                if (_discardUntil.HasValue)
                {
                    if (now < _discardUntil.Value) continue;
                    _discardUntil = null;
                }

                _anyByte = true;
                _recovering = false;

                foreach (string frame in _decoder.Feed(_readBuffer, count))
                {
                    Handle(Mcp737elProtocol.Parse(frame));
                    if (State != CpFlightSessionState.Starting && State != CpFlightSessionState.Ready) return;
                    // A recovery started: the rest of this read belongs to the old session.
                    if (_discardUntil.HasValue) break;
                }
            }
        }

        private void CheckStartup()
        {
            var now = _now();

            if (!_anyByte)
            {
                bool waitingForDiscard = _discardUntil.HasValue && now < _discardUntil.Value;
                bool mayResend = _resendQ001 || _recovering;
                if (mayResend && !waitingForDiscard && now - _lastQ001 >= Q001RetryInterval)
                {
                    _lastQ001 = now;
                    if (!WriteControl(Mcp737elProtocol.QueryCommand)) return;
                }

                var limit = _recovering ? RecoveryTimeout : IdentityTimeout;
                if (now - _phaseStart > limit)
                    Fail("No answer to Q001 - not a CPFlight panel, or the port is owned by another program.");
                return;
            }

            if (!_manifestSeen && now - _lastQ001 > ManifestTimeout)
            {
                if (_recoveries < MaxRecoveries) Recover("MOD485 did not arrive");
                else Fail("The panel answered but never finished its startup.");
                return;
            }

            if (_manifestSeen && now - _manifestAt > DumpWaitTimeout)
            {
                // MOD485 seen but no state-dump message: accept commands anyway
                BeginDump(CpFlightDumpKind.Startup);
                BecomeReady();
            }
        }

        private void CheckDump()
        {
            if (_dumpKind == CpFlightDumpKind.None) return;

            var now = _now();
            bool complete = _dumpKind == CpFlightDumpKind.Startup
                ? now - _dumpLastRx >= StartupDumpQuiet
                : AllSwitchesReported() || now - _dumpStartedAt >= RestoreTimeout;
            if (!complete) return;

            var kind = _dumpKind;
            var keys = _dumpKeys.ToArray();
            _dumpKind = CpFlightDumpKind.None;
            _dumpKeys.Clear();
            StateDump?.Invoke(this, new CpFlightStateDumpEventArgs(kind, keys));
        }

        private bool AllSwitchesReported()
            => _device == null || _device.SwitchGroups.All(switchOnKey => _dumpKeys.Contains(switchOnKey) || _dumpKeys.Contains(switchOnKey + 1));

        private void Handle(CpFlightMessage message)
        {
            MessageReceived?.Invoke(this, message.Kind == CpFlightMessageKind.Serial
                ? "CHIAVE" + new string('*', message.Payload.Length)
                : message.Raw);

            if (State == CpFlightSessionState.Starting) HandleStartup(message);
            else HandleReady(message);
        }

        private void HandleStartup(CpFlightMessage message)
        {
            var now = _now();
            switch (message.Kind)
            {
                case CpFlightMessageKind.Hello:
                    _helloSeen = true;
                    break;

                case CpFlightMessageKind.Model:
                    _helloSeen = true;
                    Info.Model = message.Payload;
                    Info.Firmware = message.Firmware;
                    break;

                case CpFlightMessageKind.Serial:
                    if (_recoveries < MaxRecoveries && now - _lastQ001 < StaleChiaveWindow)
                    {
                        Recover("CHIAVE arrived straight after Q001");
                        return;
                    }
                    Info.SerialNumber = message.Payload;
                    break;

                case CpFlightMessageKind.Manifest:
                    _manifestSeen = true;
                    _manifestAt = now;
                    Info.Modules = message.Payload;
                    break;

                case CpFlightMessageKind.DisplayValue:
                    if (!_helloSeen && message.Raw == Mcp737elProtocol.StaleSessionMarker)
                    {
                        if (_recoveries < MaxRecoveries) Recover("stale-session marker received");
                        return;
                    }
                    if (_manifestSeen) FirstDumpMessage(message);
                    break;

                case CpFlightMessageKind.Key:
                    if (_manifestSeen) FirstDumpMessage(message);
                    break;
            }
        }

        private void FirstDumpMessage(CpFlightMessage message)
        {
            BeginDump(CpFlightDumpKind.Startup);
            BecomeReady();
            if (State == CpFlightSessionState.Ready) HandleReady(message);
        }

        private void HandleReady(CpFlightMessage message)
        {
            var now = _now();
            switch (message.Kind)
            {
                case CpFlightMessageKind.Key:
                    bool isSwitch = (_device?.GetSwitchGroup(message.Id) ?? -1) >= 0;
                    if (isSwitch && _dumpKind != CpFlightDumpKind.None)
                    {
                        _dumpKeys.Add(message.Id);
                        _dumpLastRx = now;
                        return;
                    }
                    KeyReceived?.Invoke(this, new CpFlightKeyEventArgs(message.Id));
                    break;

                case CpFlightMessageKind.DisplayValue:
                    if (_dumpKind != CpFlightDumpKind.None) _dumpLastRx = now;
                    // The startup dump's V message is not a current display value.
                    if (_dumpKind == CpFlightDumpKind.Startup) return;
                    if (Mcp737elProtocol.TryParseDisplayValue(message.Id, message.Payload, out double value))
                        ValueReceived?.Invoke(this, new CpFlightValueEventArgs(message.Id, value));
                    break;
            }
        }

        private void BecomeReady()
        {
            State = CpFlightSessionState.Ready;
            Ready?.Invoke(this, EventArgs.Empty);
        }

        private void BeginDump(CpFlightDumpKind kind)
        {
            _dumpKind = kind;
            _dumpKeys.Clear();
            _dumpStartedAt = _dumpLastRx = _now();
        }

        // L0195 makes the panel send a restore dump, every time (also when it is already on); L1195 cancels a pending one.
        private void TrackBatteryCommand(string command)
        {
            if (command == Mcp737elProtocol.Led(CpFlightLedAction.On, Mcp737elProtocol.BatteryLed))
            {
                if (_dumpKind == CpFlightDumpKind.Startup)
                {
                    _dumpKind = CpFlightDumpKind.Restore;
                    _dumpStartedAt = _now();
                }
                else
                {
                    BeginDump(CpFlightDumpKind.Restore);
                }
            }
            else if (command == Mcp737elProtocol.Led(CpFlightLedAction.Off, Mcp737elProtocol.BatteryLed)
                     && _dumpKind == CpFlightDumpKind.Restore)
            {
                _dumpKind = CpFlightDumpKind.None;
                _dumpKeys.Clear();
            }
        }

        // The panel is still in an old session: reset it and ask again until it answers (about 2.4 s later).
        private void Recover(string reason)
        {
            _recoveries++;
            Diagnostic?.Invoke(this, "Panel is in an old session (" + reason + "), sending K999 and starting again.");

            _decoder.Reset();
            ResetIdentity();
            if (!WriteControl(Mcp737elProtocol.EndCommand)) return;

            var now = _now();
            _discardUntil = now + RecoveryDiscard;
            _phaseStart = _lastQ001 = now;
            _anyByte = false;
            _recovering = true;
        }

        private void ResetIdentity()
        {
            _helloSeen = false;
            _manifestSeen = false;
            Info.Model = string.Empty;
            Info.Firmware = string.Empty;
            Info.SerialNumber = string.Empty;
            Info.Modules = string.Empty;
        }

        private bool WriteControl(string command)
        {
            try
            {
                _transport.Write(Mcp737elProtocol.ControlToWire(command));
                return true;
            }
            catch (Exception ex)
            {
                Fail("Write failed: " + ex.Message);
                return false;
            }
        }

        private void Fail(string reason)
        {
            FailureReason = reason;
            State = CpFlightSessionState.Failed;
            _transport.Close();
            Failed?.Invoke(this, EventArgs.Empty);
        }
    }
}
