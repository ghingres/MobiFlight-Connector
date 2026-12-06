using System;
using System.Threading;
using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Session
{
    public enum CpFlightProbeOutcome
    {
        /// <summary>An MCP737EL answered.</summary>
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

        public static CpFlightProbeResult Run(ICpFlightTransport transport, TimeSpan? timeout = null,
            Func<DateTime> now = null, Action<TimeSpan> sleep = null)
        {
            ArgumentNullException.ThrowIfNull(transport);
            var clock = now ?? (() => DateTime.UtcNow);
            var wait = sleep ?? (span => Thread.Sleep(span));
            var limit = timeout ?? DefaultTimeout;

            using (var session = new CpFlightSession(transport, clock, resendQ001: false))
            {
                try
                {
                    session.Start();
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.IO.IOException || ex is InvalidOperationException)
                {
                    return new CpFlightProbeResult { Outcome = CpFlightProbeOutcome.PortUnavailable, Message = ex.Message };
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
                            Outcome = session.Info.Model == Mcp737elModel.ModelName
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
