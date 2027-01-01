using System;
using System.Threading;
using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Session
{
    public enum CpFlightProbeOutcome
    {
        /// <summary>A CPFlight panel of a supported model answered (EL, NG or PRO).</summary>
        Recognized,
        /// <summary>A CPFlight panel of another model answered; not supported yet.</summary>
        OtherModel,
        /// <summary>The port stayed silent: not a CPFlight panel.</summary>
        Silent,
        /// <summary>The port could not be opened, or was lost while probing.</summary>
        PortUnavailable
    }

    public sealed class CpFlightProbeResult
    {
        public CpFlightProbeOutcome Outcome { get; set; }
        public string Model { get; set; } = string.Empty;
        public string Firmware { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// Asks a serial port "are you a CPFlight panel?" with Q001 and waits for KCPF and the model line. The serial
    /// number is never read out. The probe ends with K999, so that no old session is left behind.
    /// </summary>
    /// <remarks>
    /// One Q001 is not enough. MobiFlight first looks for an Arduino on the same port, at 115200 baud, and the panel drops
    /// what it receives just after that: a real MCP737EL (firmware 116) never answered a single Q001 then, and answered
    /// repeated ones after 0.3 to 1.3 seconds. So Q001 is repeated every <see cref="CpFlightSession.Q001RetryInterval"/>
    /// until the first byte arrives. A panel that was still in an old session can also send its switch positions instead
    /// of its model; it is reset and asked once more. A port that sends no message at all is not asked again.
    /// A panel that just sent its model is still starting up and ignores that K999: it finishes its startup about 7 seconds
    /// after the Q001. The first connection after a detection therefore gets no answer in time, logs a warning and succeeds
    /// at its next try, about 20 seconds after the detection. Later starts connect normally, because the panel is stored.
    /// </remarks>
    public static class CpFlightProbe
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(4);

        /// <summary>How often a port that sends messages, but no model line, is asked. It is reset with K999 in between.</summary>
        public const int MaxAttempts = 2;

        /// <param name="transport">The opened port to probe.</param>
        /// <param name="timeout">How long each attempt waits for the model line; <see cref="DefaultTimeout"/> when null.</param>
        /// <param name="now">Clock, replaced in tests.</param>
        /// <param name="sleep">Wait between polls, replaced in tests.</param>
        /// <param name="isSupportedModel">
        /// Says whether a model name reported by the panel has a device description. When null only the
        /// DefaultModel of <c>cpflight.config.json</c> counts.
        /// </param>
        public static CpFlightProbeResult Run(ICpFlightTransport transport, TimeSpan? timeout = null,
            Func<DateTime> now = null, Action<TimeSpan> sleep = null, Func<string, bool> isSupportedModel = null)
        {
            ArgumentNullException.ThrowIfNull(transport);
            var clock = now ?? (() => DateTime.UtcNow);
            var wait = sleep ?? (span => Thread.Sleep(span));
            var limit = timeout ?? DefaultTimeout;
            var isSupported = isSupportedModel ?? (model => model == CpFlightFamilyCatalog.DefaultModel);

            using var session = new CpFlightSession(transport, clock);
            var messageCount = 0;
            session.MessageReceived += (sender, text) => messageCount++;

            for (var attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                messageCount = 0;
                var result = Ask(session, clock, wait, limit, isSupported);
                if (result is not null) return result;

                // Only a device that talks like a panel is worth a second attempt.
                if (messageCount == 0) break;
            }

            return new CpFlightProbeResult
            {
                Outcome = CpFlightProbeOutcome.Silent,
                Message = messageCount == 0 ? "No answer to Q001." : $"It sent {messageCount} message(s), but not its model."
            };
        }

        /// <summary>One attempt: opens the port, sends Q001 and waits for the model. Null when the time is up without one.</summary>
        private static CpFlightProbeResult Ask(CpFlightSession session, Func<DateTime> clock, Action<TimeSpan> wait,
            TimeSpan limit, Func<string, bool> isSupported)
        {
            try
            {
                session.Start();
            }
            catch (Exception ex)
            {
                // Opening a port can fail in many ways (port in use, port gone, a name Windows rejects). Whatever the
                // reason, the probe has no answer, so the port counts as unavailable and the caller carries on.
                return new CpFlightProbeResult
                {
                    Outcome = CpFlightProbeOutcome.PortUnavailable,
                    Message = $"{ex.GetType().Name}: {ex.Message}"
                };
            }

            var start = clock();
            while (clock() - start < limit)
            {
                session.Poll();
                if (session.State == CpFlightSessionState.Failed)
                {
                    return new CpFlightProbeResult { Outcome = CpFlightProbeOutcome.PortUnavailable, Message = session.FailureReason };
                }

                if (!string.IsNullOrEmpty(session.Info.Model))
                {
                    var result = new CpFlightProbeResult
                    {
                        Outcome = isSupported(session.Info.Model)
                            ? CpFlightProbeOutcome.Recognized
                            : CpFlightProbeOutcome.OtherModel,
                        Model = session.Info.Model,
                        Firmware = session.Info.Firmware
                    };
                    session.Stop();
                    return result;
                }

                wait(TimeSpan.FromMilliseconds(10));
            }

            session.Stop();
            return null;
        }
    }
}
