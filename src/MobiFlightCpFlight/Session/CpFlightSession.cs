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
        /// <summary>
        /// The same module list, read into known modules (see <see cref="CpFlightModuleList"/>). Empty until the
        /// <c>MOD485</c> message arrives.
        /// </summary>
        public CpFlightModuleList ModuleList { get; internal set; } = CpFlightModuleList.Empty;
    }

    public sealed class CpFlightKeyEventArgs : EventArgs
    {
        /// <summary>The command the panel sent, for example "K021".</summary>
        public string Command { get; }
        public CpFlightKeyEventArgs(string command) { Command = command; }
    }

    public sealed class CpFlightValueEventArgs : EventArgs
    {
        /// <summary>The start of the message, before the value, for example "V03".</summary>
        public string Command { get; }
        /// <summary>The number as a value; Mach arrives as 0.78. For a relative knob, read <see cref="Payload"/> instead.</summary>
        public double Value { get; }
        /// <summary>The number as the panel wrote it, for example "090", or "1010" for a relative knob.</summary>
        public string Payload { get; }
        public CpFlightValueEventArgs(string command, double value, string payload) { Command = command; Value = value; Payload = payload; }
    }

    /// <summary>A value the panel reported at an FSUIPC style offset (an "E0" message).</summary>
    public sealed class CpFlightOffsetValueEventArgs : EventArgs
    {
        public int Offset { get; }
        /// <summary>The size in bytes: 1, 2 or 4.</summary>
        public int Size { get; }
        /// <summary>The raw number, for example 5152 (0x1420) for a BCD frequency of 114.20.</summary>
        public long Value { get; }
        public CpFlightOffsetValueEventArgs(int offset, int size, long value) { Offset = offset; Size = size; Value = value; }
    }

    public sealed class CpFlightStateDumpEventArgs : EventArgs
    {
        public CpFlightDumpKind Kind { get; }
        /// <summary>The commands of the switch positions (K017 or K018, and so on) reported by the dump. A switch missing here was not reported.</summary>
        public IReadOnlyCollection<string> SwitchCommands { get; }
        public CpFlightStateDumpEventArgs(CpFlightDumpKind kind, IReadOnlyCollection<string> switchCommands) { Kind = kind; SwitchCommands = switchCommands; }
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

        private readonly ICpFlightTransport transport;
        private readonly Func<DateTime> now;
        private readonly bool resendQ001;
        private readonly CpFlightFrameDecoder decoder = new CpFlightFrameDecoder();
        private readonly byte[] readBuffer = new byte[256];
        private readonly HashSet<string> dumpKeys = [];
        // The panel description that says which keys are switch positions; null while probing an unknown port.
        private readonly CpFlightDeviceDescription device;
        // Finds a key of the modules chained to the panel by its command; null when the owner drives no modules.
        private readonly Func<string, CpFlightKeyInfo> findModuleKey;
        // Finds the position knob of a module that sent a message; null when the owner drives no modules.
        private readonly Func<string, CpFlightEncoderInfo> findModuleKnob;
        // Finds the plain number a module sent; null when the owner drives no modules.
        private readonly Func<string, CpFlightValueInfo> findModuleTextValue;
        // The last position of each knob in the startup dump. A knob can report twice there, and the first number can be
        // wrong: a real audio panel sent 812 and 0.4 s later 607.
        private readonly Dictionary<string, CpFlightValueEventArgs> dumpPositions = [];

        private DateTime phaseStart;
        private DateTime lastQ001;
        private DateTime manifestAt;
        private DateTime dumpStartedAt;
        private DateTime dumpLastRx;
        private DateTime? discardUntil;
        private bool anyByte;
        private bool recovering;
        private bool helloSeen;
        private bool manifestSeen;
        private int recoveries;
        private CpFlightDumpKind dumpKind = CpFlightDumpKind.None;

        public CpFlightSessionState State { get; private set; } = CpFlightSessionState.Closed;
        public CpFlightDeviceInfo Info { get; } = new CpFlightDeviceInfo();
        public string FailureReason { get; private set; } = string.Empty;

        /// <summary>How often the stale-session recovery ran in the current start.</summary>
        public int Recoveries => recoveries;

        public event EventHandler Ready;
        public event EventHandler Failed;
        /// <summary>
        /// The panel listed its chained modules (<see cref="CpFlightDeviceInfo.ModuleList"/>). Raised before the first
        /// switch position arrives, so the owner can have the modules in place for it.
        /// </summary>
        public event EventHandler ModulesReported;
        /// <summary>A key message outside a state dump. Momentary buttons arrive when released.</summary>
        public event EventHandler<CpFlightKeyEventArgs> KeyReceived;
        /// <summary>A knob turned (absolute value). The startup dump's V message is never reported.</summary>
        public event EventHandler<CpFlightValueEventArgs> ValueReceived;
        /// <summary>A state dump is complete (startup or battery restore).</summary>
        public event EventHandler<CpFlightStateDumpEventArgs> StateDump;
        /// <summary>The panel reported a value at an offset. Only reported once the panel is ready; earlier ones are dropped.</summary>
        public event EventHandler<CpFlightOffsetValueEventArgs> OffsetValueReceived;
        /// <summary>Raw message text for diagnostics. The CHIAVE serial number is masked.</summary>
        public event EventHandler<string> MessageReceived;
        /// <summary>Notable decisions (stale session recovery), for the owner's log.</summary>
        public event EventHandler<string> Diagnostic;
        /// <summary>
        /// A handler of one of the other events threw. That is a fault in the owner's code, so it is reported on its own
        /// channel (the owner logs it as an error); without a subscriber it goes to <see cref="Diagnostic"/>.
        /// </summary>
        public event EventHandler<string> HandlerFault;

        /// <param name="resendQ001">
        /// Resend Q001 every 250 ms while no byte has arrived (the panel drops it for 2.4 s after a reset, and just after
        /// MobiFlight looked for an Arduino on the port). Switch off to send a single Q001.
        /// </param>
        /// <param name="device">
        /// The keys of the panel being driven; the session needs it to tell switch positions from momentary keys.
        /// Leave it null when probing a port whose model is not known yet: no key is then treated as a switch.
        /// </param>
        /// <param name="findModuleKey">
        /// Finds a key of a chained module by its command, or gives null. The protocol only knows K messages as keys, and
        /// a module also sends others (S001, M003). Leave it null when no modules are driven.
        /// </param>
        /// <param name="findModuleKnob">
        /// Finds the position knob of a chained module that sent a message (WXR_AN010530), or gives null. Leave it null when no
        /// modules are driven.
        /// </param>
        /// <param name="findModuleTextValue">
        /// Finds the plain number a chained module sent (HF1A1234), or gives null. Leave it null when no modules are driven.
        /// </param>
        public CpFlightSession(ICpFlightTransport transport, Func<DateTime> now = null, bool resendQ001 = true,
            CpFlightDeviceDescription device = null, Func<string, CpFlightKeyInfo> findModuleKey = null,
            Func<string, CpFlightEncoderInfo> findModuleKnob = null, Func<string, CpFlightValueInfo> findModuleTextValue = null)
        {
            ArgumentNullException.ThrowIfNull(transport);
            this.transport = transport;
            this.device = device;
            this.findModuleKey = findModuleKey;
            this.findModuleKnob = findModuleKnob;
            this.findModuleTextValue = findModuleTextValue;
            this.now = now ?? (() => DateTime.UtcNow);
            this.resendQ001 = resendQ001;
        }

        /// <summary>Opens the port and sends Q001. Throws if the port cannot be opened (UnauthorizedAccessException when it is in use).</summary>
        public void Start()
        {
            if (State == CpFlightSessionState.Starting || State == CpFlightSessionState.Ready)
                throw new InvalidOperationException("Session already started");

            decoder.Reset();
            dumpKeys.Clear();
            dumpKind = CpFlightDumpKind.None;
            ResetIdentity();
            recoveries = 0;
            recovering = false;
            discardUntil = null;
            anyByte = false;
            FailureReason = string.Empty;

            this.transport.Open();
            phaseStart = lastQ001 = this.now();
            State = CpFlightSessionState.Starting;
            WriteControl(CpFlightMcp737Protocol.QueryCommand);
        }

        /// <summary>Reads whatever has arrived and advances the startup and dump state machines.</summary>
        public void Poll()
        {
            if (State != CpFlightSessionState.Starting && State != CpFlightSessionState.Ready) return;

            if (!this.transport.IsOpen)
            {
                Fail(this.transport.ClosedMessage);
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

        /// <summary>Sends a command. Returns false before Ready, because the panel would drop it.</summary>
        public bool Send(string command)
        {
            if (State != CpFlightSessionState.Ready) return false;

            try
            {
                this.transport.Write(CpFlightMcp737Protocol.CommandToWire(command));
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
                    this.transport.Write(CpFlightMcp737Protocol.ControlToWire(CpFlightMcp737Protocol.EndCommand));
                }
                catch (Exception ex)
                {
                    // Usually the cable was pulled: the panel keeps its old session, which the next start recovers from.
                    ReportDiagnostic($"The end command could not be sent ({ex.GetType().Name}: {ex.Message}).");
                }
            }

            this.transport.Close();
            State = CpFlightSessionState.Closed;
        }

        public void Dispose()
        {
            if (State != CpFlightSessionState.Closed) Stop();
            this.transport.Dispose();
        }

        private void ReadAvailable()
        {
            int count;
            while ((count = this.transport.Read(readBuffer)) > 0)
            {
                var now = this.now();
                if (discardUntil.HasValue)
                {
                    if (now < discardUntil.Value) continue;
                    discardUntil = null;
                }

                anyByte = true;
                recovering = false;

                foreach (string frame in decoder.Feed(readBuffer, count))
                {
                    Handle(CpFlightMcp737Protocol.Parse(frame));
                    if (State != CpFlightSessionState.Starting && State != CpFlightSessionState.Ready) return;
                    // A recovery started: the rest of this read belongs to the old session.
                    if (discardUntil.HasValue) break;
                }
            }
        }

        private void CheckStartup()
        {
            var now = this.now();

            if (!anyByte)
            {
                bool waitingForDiscard = discardUntil.HasValue && now < discardUntil.Value;
                bool mayResend = this.resendQ001 || recovering;
                if (mayResend && !waitingForDiscard && now - lastQ001 >= Q001RetryInterval)
                {
                    lastQ001 = now;
                    if (!WriteControl(CpFlightMcp737Protocol.QueryCommand)) return;
                }

                var limit = recovering ? RecoveryTimeout : IdentityTimeout;
                if (now - phaseStart > limit)
                    Fail(this.transport.NoAnswerMessage);
                return;
            }

            if (!manifestSeen && now - lastQ001 > ManifestTimeout)
            {
                if (recoveries < MaxRecoveries) Recover("MOD485 did not arrive");
                else Fail("The panel answered but never finished its startup.");
                return;
            }

            if (manifestSeen && now - manifestAt > DumpWaitTimeout)
            {
                // MOD485 seen but no state-dump message: accept commands anyway
                BeginDump(CpFlightDumpKind.Startup);
                BecomeReady();
            }
        }

        // Raises where the knobs stood at the end of the startup dump.
        private void RaiseDumpPositions()
        {
            var positions = dumpPositions.Values.ToArray();
            dumpPositions.Clear();
            foreach (var position in positions) RaiseGuarded(nameof(ValueReceived), () => ValueReceived?.Invoke(this, position));
        }

        private CpFlightEncoderInfo FindPositionKnob(string raw)
            => this.device?.FindPositionKnob(raw) ?? findModuleKnob?.Invoke(raw);

        private CpFlightValueInfo FindTextValue(string raw)
            => this.device?.FindTextValueIn(raw) ?? findModuleTextValue?.Invoke(raw);

        private void CheckDump()
        {
            // Normally done when the startup dump is complete; here when the battery command replaced it by a restore dump.
            if (dumpKind != CpFlightDumpKind.Startup) RaiseDumpPositions();
            if (dumpKind == CpFlightDumpKind.None) return;

            var now = this.now();
            bool complete = dumpKind == CpFlightDumpKind.Startup
                ? now - dumpLastRx >= StartupDumpQuiet
                : AllSwitchesReported() || now - dumpStartedAt >= RestoreTimeout;
            if (!complete) return;

            var kind = dumpKind;
            var keys = dumpKeys.ToArray();
            dumpKind = CpFlightDumpKind.None;
            dumpKeys.Clear();
            RaiseGuarded(nameof(StateDump), () => StateDump?.Invoke(this, new CpFlightStateDumpEventArgs(kind, keys)));
            RaiseDumpPositions();
        }

        private bool IsModulePosition(string command)
            => findModuleKey?.Invoke(command) is { Kind: not CpFlightKeyKind.Momentary };

        private bool AllSwitchesReported()
            => this.device is null || this.device.SwitchGroups.All(group => dumpKeys.Contains(group.OnCommand) || dumpKeys.Contains(group.OffCommand));

        private void Handle(CpFlightMessage message)
        {
            // The protocol only knows K messages as keys. The device file can list any other text as a key as well, also one that
            // looks like a value: E002FB11 is the switch of the ADF2 radio.
            if (message.Kind is CpFlightMessageKind.Unknown or CpFlightMessageKind.OffsetValue
                && (this.device?.FindKey(message.Raw) is not null || findModuleKey?.Invoke(message.Raw) is not null))
            {
                message.Kind = CpFlightMessageKind.Key;
                message.Command = message.Raw;
            }
            else if (message.Kind == CpFlightMessageKind.Unknown && FindPositionKnob(message.Raw) is CpFlightEncoderInfo knob)
            {
                message.Kind = CpFlightMessageKind.DisplayValue;
                message.Command = knob.Command;
                message.Payload = message.Raw.Substring(knob.Command.Length);
            }
            else if (message.Kind == CpFlightMessageKind.Unknown && FindTextValue(message.Raw) is CpFlightValueInfo textValue)
            {
                message.Kind = CpFlightMessageKind.DisplayValue;
                message.Command = textValue.Command;
                message.Payload = message.Raw.Substring(textValue.Command.Length);
            }

            // The serial number is masked before any subscriber sees the text.
            string rawText = message.Kind == CpFlightMessageKind.Serial
                ? "CHIAVE" + new string('*', message.Payload.Length)
                : message.Raw;
            RaiseGuarded(nameof(MessageReceived), () => MessageReceived?.Invoke(this, rawText));

            if (State == CpFlightSessionState.Starting) HandleStartup(message);
            else HandleReady(message);
        }

        private void HandleStartup(CpFlightMessage message)
        {
            var now = this.now();
            switch (message.Kind)
            {
                case CpFlightMessageKind.Hello:
                    helloSeen = true;
                    break;

                case CpFlightMessageKind.Model:
                    helloSeen = true;
                    Info.Model = message.Payload;
                    Info.Firmware = message.Firmware;
                    break;

                case CpFlightMessageKind.Serial:
                    if (recoveries < MaxRecoveries && now - lastQ001 < StaleChiaveWindow)
                    {
                        Recover("CHIAVE arrived straight after Q001");
                        return;
                    }
                    Info.SerialNumber = message.Payload;
                    break;

                case CpFlightMessageKind.Manifest:
                    manifestSeen = true;
                    manifestAt = now;
                    Info.Modules = message.Payload;
                    Info.ModuleList = CpFlightModuleList.Parse(message.Payload, ReportDiagnostic);
                    RaiseGuarded(nameof(ModulesReported), () => ModulesReported?.Invoke(this, EventArgs.Empty));
                    break;

                case CpFlightMessageKind.DisplayValue:
                    if (!helloSeen && message.Raw == CpFlightMcp737Protocol.StaleSessionMarker)
                    {
                        if (recoveries < MaxRecoveries) Recover("stale-session marker received");
                        return;
                    }
                    if (manifestSeen) FirstDumpMessage(message);
                    break;

                case CpFlightMessageKind.Key:
                    if (manifestSeen) FirstDumpMessage(message);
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
            var now = this.now();
            switch (message.Kind)
            {
                case CpFlightMessageKind.Key:
                    bool isSwitch = this.device?.FindSwitchGroup(message.Command) is not null;
                    if (isSwitch && dumpKind != CpFlightDumpKind.None)
                    {
                        dumpKeys.Add(message.Command);
                        dumpLastRx = now;
                        return;
                    }
                    // The positions of the modules arrive in between those of the panel. They are passed on one by one, but
                    // the dump goes on.
                    if (dumpKind == CpFlightDumpKind.Startup && IsModulePosition(message.Command)) dumpLastRx = now;
                    RaiseGuarded(nameof(KeyReceived), () => KeyReceived?.Invoke(this, new CpFlightKeyEventArgs(message.Command)));
                    break;

                case CpFlightMessageKind.DisplayValue when FindPositionKnob(message.Raw) is not null:
                    // It does not extend the dump: a knob that keeps moving a little would then never let it end.
                    if (!CpFlightMcp737Protocol.TryParseDisplayValue(message.Payload, out double position)) break;

                    var reported = new CpFlightValueEventArgs(message.Command, position, message.Payload);
                    if (dumpKind == CpFlightDumpKind.Startup) dumpPositions[message.Command] = reported;
                    else RaiseGuarded(nameof(ValueReceived), () => ValueReceived?.Invoke(this, reported));
                    break;

                case CpFlightMessageKind.DisplayValue:
                    if (dumpKind != CpFlightDumpKind.None) dumpLastRx = now;
                    // The startup dump's V message is not a current display value.
                    if (dumpKind == CpFlightDumpKind.Startup) return;
                    if (CpFlightMcp737Protocol.TryParseDisplayValue(message.Payload, out double value))
                        RaiseGuarded(nameof(ValueReceived), () => ValueReceived?.Invoke(this, new CpFlightValueEventArgs(message.Command, value, message.Payload)));
                    break;

                case CpFlightMessageKind.OffsetValue:
                    // Not part of the switch state dumps, so it neither extends nor ends one.
                    RaiseGuarded(nameof(OffsetValueReceived),
                        () => OffsetValueReceived?.Invoke(this, new CpFlightOffsetValueEventArgs(message.Offset, message.Size, message.RawValue)));
                    break;
            }
        }

        private void BecomeReady()
        {
            State = CpFlightSessionState.Ready;
            RaiseGuarded(nameof(Ready), () => Ready?.Invoke(this, EventArgs.Empty));
        }

        private void BeginDump(CpFlightDumpKind kind)
        {
            dumpKind = kind;
            dumpKeys.Clear();
            dumpPositions.Clear();
            dumpStartedAt = dumpLastRx = this.now();
        }

        // The "on" command of the PanelPower output (L0195 on the MCP737) makes the panel send a restore dump, every time
        // (also when it is already on); the "off" command (L1195) cancels a pending one.
        private void TrackBatteryCommand(string command)
        {
            var power = this.device?.PanelPowerOutput;
            if (power is null) return;

            if (command == power.ToCommand(CpFlightOutputInfo.OnState))
            {
                if (dumpKind == CpFlightDumpKind.Startup)
                {
                    dumpKind = CpFlightDumpKind.Restore;
                    dumpStartedAt = this.now();
                }
                else
                {
                    BeginDump(CpFlightDumpKind.Restore);
                }
            }
            else if (command == power.ToCommand(CpFlightOutputInfo.OffState)
                     && dumpKind == CpFlightDumpKind.Restore)
            {
                dumpKind = CpFlightDumpKind.None;
                dumpKeys.Clear();
            }
        }

        // The panel is still in an old session: reset it and ask again until it answers (about 2.4 s later).
        private void Recover(string reason)
        {
            recoveries++;
            ReportDiagnostic("Panel is in an old session (" + reason + "), sending K999 and starting again.");

            decoder.Reset();
            ResetIdentity();
            if (!WriteControl(CpFlightMcp737Protocol.EndCommand)) return;

            var now = this.now();
            discardUntil = now + RecoveryDiscard;
            phaseStart = lastQ001 = now;
            anyByte = false;
            recovering = true;
        }

        private void ResetIdentity()
        {
            helloSeen = false;
            manifestSeen = false;
            Info.Model = string.Empty;
            Info.Firmware = string.Empty;
            Info.SerialNumber = string.Empty;
            Info.Modules = string.Empty;
            Info.ModuleList = CpFlightModuleList.Empty;
        }

        private bool WriteControl(string command)
        {
            try
            {
                this.transport.Write(CpFlightMcp737Protocol.ControlToWire(command));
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
            this.transport.Close();
            RaiseGuarded(nameof(Failed), () => Failed?.Invoke(this, EventArgs.Empty));
        }

        /// <summary>
        /// Raises one event for the owner. An exception thrown by a subscriber is reported and then dropped: it is a
        /// fault of the owner's code, not of the connection, so it must neither be mistaken for a read error (which would
        /// fail the session and reconnect the panel) nor stop the poll that is delivering the other messages.
        /// </summary>
        /// <param name="eventName">Name of the event, for the report.</param>
        /// <param name="raise">Invokes the event.</param>
        private void RaiseGuarded(string eventName, Action raise)
        {
            try
            {
                raise();
            }
            catch (Exception ex)
            {
                ReportHandlerFault($"A handler of {eventName} threw {ex.GetType().Name}: {ex.Message}");
            }
        }

        private void ReportHandlerFault(string text)
        {
            if (HandlerFault is null)
            {
                ReportDiagnostic(text);
                return;
            }

            try
            {
                HandlerFault.Invoke(this, text);
            }
            catch (Exception)
            {
                // The fault subscriber failed as well; there is nowhere left to report that.
            }
        }

        /// <summary>
        /// Sends a note to the <see cref="Diagnostic"/> subscribers. It never throws, because it is called from error
        /// paths where a second exception would hide the first.
        /// </summary>
        private void ReportDiagnostic(string text)
        {
            try
            {
                Diagnostic?.Invoke(this, text);
            }
            catch (Exception)
            {
                // The diagnostic subscriber itself failed; there is nowhere left to report that.
            }
        }
    }
}
