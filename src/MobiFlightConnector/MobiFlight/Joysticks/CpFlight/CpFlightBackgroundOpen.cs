using MobiFlightCpFlight.Session;
using System;
using System.Threading.Tasks;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// Makes a TCP/IP connection in the background, so a slow or unreachable device never blocks the thread that polls the
    /// controllers. Not thread safe: the owner calls every member with its own lock held.
    /// </summary>
    internal sealed class CpFlightBackgroundOpen
    {
        private readonly ICpFlightAsyncOpen transport;

        // Null while no attempt is running.
        private Task pending;

        public CpFlightBackgroundOpen(ICpFlightAsyncOpen transport)
        {
            ArgumentNullException.ThrowIfNull(transport);

            this.transport = transport;
        }

        /// <summary>True while an attempt is running or its result was not picked up yet.</summary>
        public bool IsStarted => pending is not null;

        /// <summary>Starts an attempt.</summary>
        public void Start() => pending = transport.OpenAsync();

        /// <summary>Picks up the result of the attempt.</summary>
        /// <param name="failure">Why it failed, with the stage it failed at; null when the connection was made.</param>
        /// <returns>False while the attempt is still running.</returns>
        public bool TryFinish(out string failure)
        {
            failure = null;
            if (pending is null || !pending.IsCompleted) return false;

            var finished = pending;
            pending = null;
            if (finished.IsFaulted)
            {
                var error = finished.Exception?.GetBaseException();
                var stage = error is CpFlightConnectException connectError ? $"{connectError.Stage} stage: " : string.Empty;
                failure = $"{stage}{error?.Message}";
            }

            return true;
        }

        /// <summary>
        /// Gives up a running attempt. It ends in an error once the transport is closed, and nobody reads that task any more, so
        /// its error is picked up here to keep it out of the unobserved task exceptions.
        /// </summary>
        public void Abandon()
        {
            pending?.ContinueWith(
                finished => { _ = finished.Exception; },
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            pending = null;
        }
    }
}
