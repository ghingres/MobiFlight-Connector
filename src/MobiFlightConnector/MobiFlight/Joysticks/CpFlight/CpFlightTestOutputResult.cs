namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>What happened when the guided output test asked a panel to switch an output.</summary>
    public enum CpFlightTestOutputResult
    {
        /// <summary>The output was switched (the command is on its way to the panel).</summary>
        Ok,

        /// <summary>No CPFlight panel with that model and name is running.</summary>
        NoPanel,

        /// <summary>The panel has not finished its start-up, or is not connected.</summary>
        NotReady,

        /// <summary>The output is not one the test may switch: it is unknown, or not a plain LED.</summary>
        NotAllowed
    }
}
