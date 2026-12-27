using MobiFlight.BrowserMessages.Outgoing;
using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Protocol;
using MobiFlightCpFlight.Session;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
        private readonly Action clearValues;
        private readonly Action<CpFlightCaptureUpdate> publishCaptures;
        private readonly Func<List<CpFlightCaptureState>> getCaptures;
        private readonly Func<string, string, string, bool> addCaptureMark;
        private readonly Action<string> openFolder;

        // Catalogue problems and models that no family lists are logged once, not on every request of the dialog.
        private readonly HashSet<string> reported = [];

        /// <param name="getExecutionManager">Gives the execution manager that restarts the controllers after a change.</param>
        /// <param name="publish">Sends a message to the frontend. Defaults to the message exchange; tests replace it.</param>
        /// <param name="listPorts">Lists the serial ports of this PC. Defaults to the real ports; tests replace it.</param>
        /// <param name="clearValues">Empties the stored panel values. Defaults to the joystick manager's store; tests replace it.</param>
        /// <param name="publishCaptures">Sends the capture state to the frontend. Defaults to the message exchange; tests replace it.</param>
        /// <param name="getCaptures">Lists the panels that are being captured. Defaults to the joystick manager; tests replace it.</param>
        /// <param name="addCaptureMark">Adds a note (model, name, text) to a panel's capture; false when it is not capturing. Defaults to the joystick manager; tests replace it.</param>
        /// <param name="openFolder">Opens a folder in the file explorer. Defaults to the shell; tests replace it.</param>
        internal CpFlightSettingsHandler(
            Func<ExecutionManager> getExecutionManager,
            Action<CpFlightSettingsUpdate> publish = null,
            Func<List<CpFlightPortOption>> listPorts = null,
            Action clearValues = null,
            Action<CpFlightCaptureUpdate> publishCaptures = null,
            Func<List<CpFlightCaptureState>> getCaptures = null,
            Func<string, string, string, bool> addCaptureMark = null,
            Action<string> openFolder = null)
        {
            ArgumentNullException.ThrowIfNull(getExecutionManager);
            this.getExecutionManager = getExecutionManager;
            this.publish = publish ?? (update => MessageExchange.Instance.Publish(update));
            this.listPorts = listPorts ?? ListSerialPorts;
            this.clearValues = clearValues ?? (() => getExecutionManager()?.GetJoystickManager()?.ClearCpFlightValues());
            this.publishCaptures = publishCaptures ?? (update => MessageExchange.Instance.Publish(update));
            this.getCaptures = getCaptures ?? (() => getExecutionManager()?.GetJoystickManager()?.GetCpFlightCaptures() ?? []);
            this.addCaptureMark = addCaptureMark ?? ((model, name, text) =>
                getExecutionManager()?.GetJoystickManager()?.AddCpFlightCaptureMark(model, name, text) ?? false);
            this.openFolder = openFolder ?? OpenInFileExplorer;
        }

        /// <summary>
        /// Adds the owner's note to the capture file of one panel and sends the dialog the capture state again, so it
        /// can show when a capture has stopped. An empty note is ignored. A failure is logged and never thrown.
        /// </summary>
        public void Handle(CommandAddCpFlightCaptureMark message)
        {
            if (message is null || string.IsNullOrWhiteSpace(message.Text)) return;

            try
            {
                if (!addCaptureMark(message.Model, message.Name, message.Text))
                {
                    Log.Instance.log(
                        $"CPFlight note not added: {message.Model} {message.Name} is not capturing (capture off, panel disabled or the file reached its size limit).",
                        LogSeverity.Warn);
                }
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight note could not be added: {ex.Message}", LogSeverity.Error);
            }

            TryPublishCaptures();
        }

        /// <summary>Sends the dialog the capture state of every running panel.</summary>
        public void Handle(CommandRequestCpFlightCaptures message) => TryPublishCaptures();

        /// <summary>
        /// Opens the folder with the capture files in the file explorer. The folder is created first when it does not
        /// exist yet, so the button always opens something. A failure is logged and never thrown.
        /// </summary>
        public void Handle(CommandOpenCpFlightCaptureFolder message)
        {
            try
            {
                var folder = Path.GetFullPath(CpFlightCaptureWriter.DefaultFolder);
                Directory.CreateDirectory(folder);
                openFolder(folder);
            }
            catch (Exception ex)
            {
                Log.Instance.log($"The CPFlight capture folder could not be opened: {ex.Message}", LogSeverity.Error);
            }
        }

        private static void OpenInFileExplorer(string folder)
            => Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });

        /// <summary>Sends the capture state to the dialog and logs, instead of throwing, when that is not possible.</summary>
        private void TryPublishCaptures()
        {
            try
            {
                var captures = getCaptures()
                    .Select(state => new CpFlightCaptureStatus
                    {
                        Model = state.Model,
                        Name = state.Name,
                        IsActive = state.IsActive,
                        FileName = state.FileName,
                    })
                    .ToList();

                publishCaptures(new CpFlightCaptureUpdate { Captures = captures });
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight capture state could not be sent to the dialog: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>
        /// Forgets the values the CPFlight panels reported at their offsets. Nothing else changes: the panels, the
        /// settings and the connections stay as they are. A failure is logged and never thrown.
        /// </summary>
        public void Handle(CommandClearCpFlightValues message)
        {
            try
            {
                clearValues();
                Log.Instance.log("CPFlight panel values cleared.", LogSeverity.Info);
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight panel values could not be cleared: {ex.Message}", LogSeverity.Error);
            }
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

            // The dialog also shows which panels are capturing right now.
            TryPublishCaptures();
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
        private List<CpFlightModelOption> GetModelOptions()
        {
            ReportCatalogProblems();

            var options = CpFlightDeviceCatalog.All
                .GroupBy(device => device.Model)
                .Select(group => group.First())
                .OrderBy(device => device.Model)
                .Select(CreateModelOption)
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

        /// <summary>
        /// A model of the device files, with what the family catalogue adds: its family and the connection defaults. A
        /// model that the catalogue does not list still works (so a user's own device file is usable); it has no family
        /// and starts with the general TCP port.
        /// </summary>
        private CpFlightModelOption CreateModelOption(CpFlightDeviceDescription device)
        {
            var family = CpFlightFamilyCatalog.FindFamilyOf(device.Model);
            var catalogModel = CpFlightFamilyCatalog.FindModel(device.Model);

            if (family is null && reported.Add("unlisted " + device.Model))
            {
                Log.Instance.log(
                    $"CPFlight model {device.Model} ({device.SourceName}) is not in the family catalogue {CpFlightFamilyCatalog.FileName}; it is offered without a family.",
                    LogSeverity.Info);
            }

            return new CpFlightModelOption
            {
                Model = device.Model,
                Label = device.Label,
                Connections = device.Connections.ToList(),
                Family = family?.Id ?? string.Empty,
                FamilyLabel = family?.Label ?? string.Empty,
                DefaultHost = catalogModel?.TcpDefaults?.Host ?? string.Empty,
                DefaultTcpPort = catalogModel?.TcpDefaults?.Port ?? CpFlightEndpoint.DefaultTcpPort,
            };
        }

        // The catalogue only adds information, so a damaged file is a warning and the dialog still works.
        private void ReportCatalogProblems()
        {
            foreach (var problem in CpFlightFamilyCatalog.Problems)
            {
                if (reported.Add(problem))
                {
                    Log.Instance.log($"CPFlight family catalogue: {problem}", LogSeverity.Warn);
                }
            }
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
