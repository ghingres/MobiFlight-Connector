using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Threading;

namespace MobiFlight.Joysticks.CpFlight
{
    /// <summary>
    /// A module chained to a CPFlight panel, for example the captain's EFIS panel, as a MobiFlight controller of its own.
    /// MobiFlight allows eight axes per controller and the MCP alone uses seven, so the modules cannot be part of it.
    /// <para>
    /// The module has no connection: the panel (<see cref="CpFlightMcp737"/>) receives its messages and hands them to
    /// <see cref="Inputs"/>, and its outputs go out through the panel's connection. It shares the panel's lock.
    /// </para>
    /// </summary>
    internal sealed class CpFlightModuleController : CpFlightController
    {
        /// <summary>
        /// The id of the module as the panel reports it, for example "EFI1". A module with several device files has a controller
        /// for each; the later ones have a number behind the id ("ASP1-2").
        /// </summary>
        public string ModuleId { get; }

        /// <summary>What the module has, with the placeholders filled in.</summary>
        internal CpFlightDeviceDescription Description => device;

        /// <summary>Takes the messages of this module. The panel calls it with the gate held.</summary>
        internal CpFlightInputMapper Inputs => inputs;

        /// <summary>False once the controller was shut down, for example because the user switched it off. Read it with the gate held.</summary>
        internal bool IsInUse => !shutdown;

        /// <param name="definition">The joystick definition of the module.</param>
        /// <param name="module">The entry of the module table with its device description.</param>
        /// <param name="endpoint">The panel the module is chained to.</param>
        /// <param name="connection">The connection of that panel.</param>
        /// <param name="gate">The lock of that panel; the caller holds it.</param>
        /// <param name="now">The clock, replaced by a fake one in tests.</param>
        public CpFlightModuleController(JoystickDefinition definition, CpFlightModuleDevice module, CpFlightEndpoint endpoint,
            CpFlightConnection connection, Lock gate, Func<DateTime> now)
            : base(definition, module.Device.Joystick.InstanceName, SerialFor(endpoint, module.Id), endpoint.ConnectionText,
                  module.Device, connection, gate, now)
        {
            ModuleId = module.Id;

            // The first messages arrive before the owner connects the controller, and they need the buttons.
            EnumerateOnce();

            // The session is already running, so the start that sets the known states of the outputs has been missed.
            outputs.Restart();
        }

        /// <summary>The controller serial of a module: the serial of its panel followed by the module id.</summary>
        internal static string SerialFor(CpFlightEndpoint endpoint, string moduleId) => $"{endpoint.ControllerSerial}-{moduleId}";

        public override void Connect(IntPtr handle)
        {
            lock (gate)
            {
                EnumerateOnce();
            }
        }

        /// <summary>Ends the use of this module. The panel and its connection go on.</summary>
        public override void Shutdown()
        {
            lock (gate)
            {
                shutdown = true;
            }

            base.Shutdown();
        }
    }
}
