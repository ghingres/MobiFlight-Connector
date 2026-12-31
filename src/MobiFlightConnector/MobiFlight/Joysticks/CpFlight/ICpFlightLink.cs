using System;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// What a CPFlight controller needs from the connection it talks through, whatever the device behind it speaks: the MCP737
    /// session (<see cref="CpFlightConnection"/>) or the messages of the Ethernet CDU (<see cref="CpFlightCduConnection"/>).
    /// </summary>
    internal interface ICpFlightLink
    {
        /// <summary>Raised right after a connection was made. Outputs restart from a clean slate here.</summary>
        event EventHandler Started;

        /// <summary>Raised when the device accepts commands.</summary>
        event EventHandler Ready;

        /// <summary>True while the device accepts commands.</summary>
        bool IsReady { get; }

        /// <summary>Sends one command. Returns false when it could not be sent.</summary>
        bool Send(string command);

        /// <summary>Writes a line of the program itself to the capture file. Does nothing while nothing is captured.</summary>
        void NoteInCapture(string text);
    }
}
