using System.Threading.Tasks;

namespace MobiFlightCpFlight.Session
{
    /// <summary>
    /// A transport whose connection can take seconds (TCP/IP: name lookup, connect timeout). The owner opens it in the
    /// background first, so the thread that polls the panels is never blocked; the later
    /// <see cref="ICpFlightTransport.Open"/> then finds the connection ready and returns at once.
    /// A serial port opens in milliseconds and does not need this.
    /// </summary>
    public interface ICpFlightAsyncOpen
    {
        /// <summary>
        /// Connects without blocking the caller. Faults with a <see cref="CpFlightConnectException"/> that names the
        /// stage that failed.
        /// </summary>
        Task OpenAsync();
    }
}
