using MobiFlight.BrowserMessages.Outgoing;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;

namespace MobiFlight.BrowserMessages.Incoming.Handler
{
    /// <summary>
    /// Serves the CPFlight dialog of the Controller Management page: answers requests for the CPFlight settings and
    /// applies the panels and the auto-detect switch the user changed.
    /// </summary>
    public class CpFlightSettingsHandler
    {
        private readonly Func<ExecutionManager> getExecutionManager;
        private readonly Action<CpFlightSettingsUpdate> publish;
        private readonly Func<List<CpFlightPortOption>> listPorts;

        /// <param name="getExecutionManager">Gives the execution manager that restarts the controllers after a change.</param>
        /// <param name="publish">Sends a message to the frontend. Defaults to the message exchange; tests replace it.</param>
        /// <param name="listPorts">Lists the serial ports of this PC. Defaults to the real ports; tests replace it.</param>
        internal CpFlightSettingsHandler(
            Func<ExecutionManager> getExecutionManager,
            Action<CpFlightSettingsUpdate> publish = null,
            Func<List<CpFlightPortOption>> listPorts = null)
        {
            ArgumentNullException.ThrowIfNull(getExecutionManager);
            this.getExecutionManager = getExecutionManager;
            this.publish = publish ?? (update => MessageExchange.Instance.Publish(update));
            this.listPorts = listPorts ?? ListSerialPorts;
        }

        /// <summary>Answers the frontend with the current settings and a fresh port list.</summary>
        public void Handle(CommandRequestCpFlightSettings message)
        {
            try
            {
                PublishCurrentSettings(problems: []);
            }
            catch (Exception ex)
            {
                // Nothing can be sent when publishing itself failed; the log is the only place left to say so.
                Log.Instance.log($"CPFlight settings could not be sent to the dialog: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>
        /// Checks the new list, stores it and restarts the controllers so the change takes effect. When the list has
        /// problems nothing is stored and the problems are sent back to the dialog.
        /// </summary>
        public void Handle(CommandUpdateCpFlightSettings message)
        {
            if (message is null) return;

            // A missing list is a broken message, not "remove everything": an empty list says that.
            if (message.Endpoints is null)
            {
                Log.Instance.log("CPFlight settings not saved: the message has no endpoint list.", LogSeverity.Warn);
                TryPublishCurrentSettings([new CpFlightProblem(CpFlightProblemCode.ListMissing)]);
                return;
            }

            var problems = CpFlightEndpointList.Validate(message.Endpoints, GetConnectionsByModel(GetModelOptions()));
            if (problems.Count > 0)
            {
                Log.Instance.log($"CPFlight settings not saved: {string.Join(" ", problems.Select(problem => problem.Describe()))}", LogSeverity.Warn);
                TryPublishCurrentSettings(problems);
                return;
            }

            try
            {
                CpFlightSettings.Save(message.Endpoints, message.AutoDetect);
            }
            catch (Exception ex)
            {
                // The user settings file could not be written (locked, read-only, disk full). Tell the dialog, so it does
                // not wait for an answer that never comes, and keep the controllers as they are.
                Log.Instance.log($"CPFlight settings could not be saved: {ex.Message}", LogSeverity.Error);
                TryPublishCurrentSettings([new CpFlightProblem(CpFlightProblemCode.SaveFailed, detail: ex.Message)]);
                return;
            }

            Log.Instance.log(
                $"CPFlight settings saved: {message.Endpoints.Count} panel(s), auto-detect {(message.AutoDetect ? "on" : "off")}.",
                LogSeverity.Info);

            RestartControllers();
            TryPublishCurrentSettings(problems: []);
        }

        /// <summary>Publishes the settings and logs, instead of throwing, when that is not possible.</summary>
        private void TryPublishCurrentSettings(List<CpFlightProblem> problems)
        {
            try
            {
                PublishCurrentSettings(problems);
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight settings could not be sent to the dialog: {ex.Message}", LogSeverity.Error);
            }
        }

        private void RestartControllers()
        {
            try
            {
                // CPFlight panels are connected by the HID controller manager, so it has to start again to see the change.
                getExecutionManager()?.RestartJoystickManager();
            }
            catch (Exception ex)
            {
                Log.Instance.log($"Failed to restart controllers after a CPFlight settings change: {ex.Message}", LogSeverity.Error);
            }
        }

        private void PublishCurrentSettings(List<CpFlightProblem> problems)
        {
            publish(new CpFlightSettingsUpdate
            {
                Endpoints = CpFlightSettings.LoadEndpoints(),
                AutoDetect = CpFlightSettings.AutoDetect,
                Models = GetModelOptions(),
                DefaultTcpPort = CpFlightEndpoint.DefaultTcpPort,
                DefaultConnectTimeoutSeconds = CpFlightEndpoint.DefaultConnectTimeoutSeconds,
                Ports = listPorts(),
                Problems = problems,
            });
        }

        /// <summary>
        /// The models that have a device description file, with the ways each can be connected. Falls back to the
        /// MCP737EL (USB only) when no file was found, so the dialog is never left without a model.
        /// </summary>
        private static List<CpFlightModelOption> GetModelOptions()
        {
            var options = CpFlightDeviceCatalog.All
                .GroupBy(device => device.Model)
                .Select(group => group.First())
                .OrderBy(device => device.Model)
                .Select(device => new CpFlightModelOption
                {
                    Model = device.Model,
                    Label = device.Label,
                    Connections = device.Connections.ToList(),
                })
                .ToList();

            if (options.Count == 0)
            {
                options.Add(new CpFlightModelOption
                {
                    Model = CpFlightMcp737Models.El,
                    Label = CpFlightMcp737Models.El,
                    Connections = [CpFlightEndpointType.Serial],
                });
            }

            return options;
        }

        private static Dictionary<string, IReadOnlyList<CpFlightEndpointType>> GetConnectionsByModel(List<CpFlightModelOption> options)
            => options.ToDictionary(option => option.Model, option => (IReadOnlyList<CpFlightEndpointType>)option.Connections);

        /// <summary>Lists the serial ports: likely CPFlight panels (FTDI chips) first, then all others in name order.</summary>
        private static List<CpFlightPortOption> ListSerialPorts()
        {
            try
            {
                var candidatePorts = CpFlightPortLocator
                    .FindCandidates(reportProblem: text => Log.Instance.log(text, LogSeverity.Warn))
                    .Select(candidate => candidate.PortName)
                    .ToList();
                var otherPorts = SerialPort.GetPortNames().Where(port => !candidatePorts.Contains(port)).OrderBy(port => port);

                return [
                    .. candidatePorts.Select(port => new CpFlightPortOption { PortName = port, IsCandidate = true }),
                    .. otherPorts.Select(port => new CpFlightPortOption { PortName = port, IsCandidate = false }),
                ];
            }
            catch (Exception ex)
            {
                Log.Instance.log($"Cannot list the serial ports: {ex.Message}", LogSeverity.Warn);
                return [];
            }
        }
    }
}
