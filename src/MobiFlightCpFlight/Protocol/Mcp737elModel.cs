namespace MobiFlightCpFlight.Protocol
{
    /// <summary>
    /// The one piece of MCP737EL knowledge that stays in code: the model name the panel reports in its
    /// identification line. Everything else (keys, outputs, displays) lives in the device description file
    /// <c>mcp737el.cpflight.json</c>; see <see cref="CpFlightDeviceDescription"/>.
    /// </summary>
    public static class Mcp737elModel
    {
        /// <summary>The model name on the wire, and the value of "Model" in the device description file.</summary>
        public const string ModelName = "MCP737EL";
    }
}
