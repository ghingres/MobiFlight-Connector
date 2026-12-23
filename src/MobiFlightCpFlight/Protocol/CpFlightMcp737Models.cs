namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// The model names of the MCP737 family that stay in code: the name a panel reports in its identification line.
    /// Everything else (keys, outputs, displays) lives in the device description file of the model, for example
    /// <c>mcp737el.cpflight.json</c>; see <see cref="CpFlightDeviceDescription"/>.
    /// </summary>
    public static class CpFlightMcp737Models
    {
        /// <summary>
        /// The MCP737EL: its name on the wire, and the value of "Model" in <c>mcp737el.cpflight.json</c>.
        /// It is also the model a new endpoint gets until the user picks another one.
        /// </summary>
        public const string El = "MCP737EL";
    }
}
