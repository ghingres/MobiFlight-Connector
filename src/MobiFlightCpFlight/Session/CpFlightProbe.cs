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
    /// Asks a serial port "are you a CPFlight panel?" with one Q001 and waits for KCPF and the model line. The serial
    /// number is never read out. The probe resets the panel (K999) afterwards, so the real session starts clean.
    /// </summary>
    public static class CpFlightProbe
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(4);

        /// <param name="transport">The opened port to probe.</param>
        /// <param name="timeout">How long to wait for the model line; <see cref="DefaultTimeout"/> when null.</param>
        /// <param name="now">Clock, replaced in tests.</param>
        /// <param name="sleep">Wait between polls, replaced in tests.</param>
        /// <param name="isSupportedModel">
        /// Says whether a model name reported by the panel has a device description. When null only the MCP737EL counts,
        /// which keeps callers that know no catalog working.
        /// </param>
        public static CpFlightProbeResult Run(ICpFlightTransport transport, TimeSpan? timeout = null,
            Func<DateTime> now = null, Action<TimeSpan> sleep = null, Func<string, bool> isSupportedModel = null)
        {
            ArgumentNullException.ThrowIfNull(transport);
            var clock = now ?? (() => DateTime.UtcNow);
            var wait = sleep ?? (span => Thread.Sleep(span));
            var limit = timeout ?? DefaultTimeout;
            var isSupported = isSupportedModel ?? (model => model == CpFlightMcp737Models.El);

            using (var session = new CpFlightSession(transport, clock, resendQ001: false))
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
                return new CpFlightProbeResult { Outcome = CpFlightProbeOutcome.Silent, Message = "No answer to Q001." };
            }
        }
    }
}
