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
        private readonly Action<CpFlightChecklistUpdate> publishChecklist;
        private readonly Func<string, CpFlightDeviceDescription> findDevice;
        private readonly Func<string, CpFlightDeviceDescription> findModule;
        private readonly Func<string, string, bool> resetPanel;
        private readonly Func<string, string, string, string, bool, string, bool, CpFlightTestOutputResult> setTestOutput;
        private readonly Func<string, string, string, string, bool, CpFlightTestOutputResult> prepareWindow;
        private readonly Action<string, string, string> endOutputTest;
        private readonly Func<bool> isConfigRunning;
        private readonly Action<CpFlightOutputTestResult> publishTestResult;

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
        /// <param name="publishChecklist">Sends a capture checklist to the frontend. Defaults to the message exchange; tests replace it.</param>
        /// <param name="findDevice">Finds the device description of a model. Defaults to the device catalogue; tests replace it.</param>
        /// <param name="findModule">Finds the device description of a chained module by its id. Defaults to the module catalogue; tests replace it.</param>
        /// <param name="resetPanel">Resets the panel (model, name); false when it is not running. Defaults to the joystick manager; tests replace it.</param>
        /// <param name="setTestOutput">Switches an output (model, name, output id, on, value, leave as is) for the output test. Defaults to the joystick manager; tests replace it.</param>
        /// <param name="prepareWindow">Prepares or clears a window (model, name, display id, prepare) for a capture step. Defaults to the joystick manager; tests replace it.</param>
        /// <param name="endOutputTest">Ends the output test of a panel (model, name). Defaults to the joystick manager; tests replace it.</param>
        /// <param name="isConfigRunning">True while a config or the test mode runs. Defaults to the execution manager; tests replace it.</param>
        /// <param name="publishTestResult">Sends the answer to an output test request. Defaults to the message exchange; tests replace it.</param>
        internal CpFlightSettingsHandler(
            Func<ExecutionManager> getExecutionManager,
            Action<CpFlightSettingsUpdate> publish = null,
            Func<List<CpFlightPortOption>> listPorts = null,
            Action clearValues = null,
            Action<CpFlightCaptureUpdate> publishCaptures = null,
            Func<List<CpFlightCaptureState>> getCaptures = null,
            Func<string, string, string, bool> addCaptureMark = null,
            Action<string> openFolder = null,
            Action<CpFlightChecklistUpdate> publishChecklist = null,
            Func<string, CpFlightDeviceDescription> findDevice = null,
            Func<string, CpFlightDeviceDescription> findModule = null,
            Func<string, string, bool> resetPanel = null,
            Func<string, string, string, string, bool, string, bool, CpFlightTestOutputResult> setTestOutput = null,
            Func<string, string, string, string, bool, CpFlightTestOutputResult> prepareWindow = null,
            Action<string, string, string> endOutputTest = null,
            Func<bool> isConfigRunning = null,
            Action<CpFlightOutputTestResult> publishTestResult = null)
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
            this.publishChecklist = publishChecklist ?? (update => MessageExchange.Instance.Publish(update));
            this.findDevice = findDevice ?? CpFlightDeviceCatalog.Find;
            this.findModule = findModule ?? (moduleId => CpFlightModuleDeviceCatalog.All.FirstOrDefault(module => module.Id == moduleId)?.Device);
            this.resetPanel = resetPanel ?? ((model, name) => getExecutionManager()?.GetJoystickManager()?.ResetCpFlightPanel(model, name) ?? false);
            this.setTestOutput = setTestOutput ?? ((model, name, moduleId, outputId, on, value, leaveAsIs) =>
                getExecutionManager()?.GetJoystickManager()?.SetCpFlightTestOutput(model, name, outputId, on, value, leaveAsIs, moduleId) ?? CpFlightTestOutputResult.NoPanel);
            this.prepareWindow = prepareWindow ?? ((model, name, moduleId, displayId, prepare) =>
                getExecutionManager()?.GetJoystickManager()?.PrepareCpFlightWindow(model, name, displayId, prepare, moduleId) ?? CpFlightTestOutputResult.NoPanel);
            this.endOutputTest = endOutputTest ?? ((model, name, moduleId) => getExecutionManager()?.GetJoystickManager()?.EndCpFlightOutputTest(model, name, moduleId));
            this.isConfigRunning = isConfigRunning ?? (() =>
                getExecutionManager() is { } manager && (manager.IsStarted() || manager.TestModeIsStarted()));
            this.publishTestResult = publishTestResult ?? (result => MessageExchange.Instance.Publish(result));
        }

        /// <summary>
        /// Resets one panel: its session ends with K999 and starts again, so every LED the firmware does not drive itself
        /// goes off and the config's outputs are sent again. It is allowed while a config runs, because it is the way out
        /// of unusual panel behaviour. A failure is logged and never thrown.
        /// </summary>
        public void Handle(CommandResetCpFlightPanel message)
        {
            if (message is null) return;

            try
            {
                if (!resetPanel(message.Model, message.Name))
                {
                    Log.Instance.log($"CPFlight panel {message.Model} {message.Name} was not reset: it is not running.", LogSeverity.Warn);
                }
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight panel {message.Model} {message.Name} could not be reset: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>
        /// Switches one LED for the guided output test and answers with a <see cref="CpFlightOutputTestResult"/>. The
        /// request is refused while a config or the test mode runs, because the config owns the LEDs then. A failure is
        /// logged and answered as "NotReady"; nothing is thrown.
        /// </summary>
        public void Handle(CommandSetCpFlightTestOutput message)
        {
            if (message is null) return;

            string result;
            try
            {
                result = isConfigRunning()
                    ? "ConfigRunning"
                    : setTestOutput(message.Model, message.Name, message.ModuleId, message.OutputId, message.On, message.Value, message.LeaveAsIs).ToString();
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight output test for {message.Model} {message.Name} failed: {ex.Message}", LogSeverity.Error);
                result = nameof(CpFlightTestOutputResult.NotReady);
            }

            try
            {
                publishTestResult(new CpFlightOutputTestResult
                {
                    Model = message.Model ?? string.Empty,
                    Name = message.Name ?? string.Empty,
                    ModuleId = message.ModuleId ?? string.Empty,
                    OutputId = message.OutputId ?? string.Empty,
                    Result = result,
                });
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight output test result could not be sent to the dialog: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>
        /// Prepares or clears one window for a capture step and answers with a <see cref="CpFlightOutputTestResult"/>
        /// (its output id is the display id). Refused while a config or the test mode runs. A failure is logged and
        /// answered as "NotReady"; nothing is thrown.
        /// </summary>
        public void Handle(CommandPrepareCpFlightWindow message)
        {
            if (message is null) return;

            string result;
            try
            {
                result = isConfigRunning()
                    ? "ConfigRunning"
                    : prepareWindow(message.Model, message.Name, message.ModuleId, message.DisplayId, message.Prepare).ToString();
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight window step for {message.Model} {message.Name} failed: {ex.Message}", LogSeverity.Error);
                result = nameof(CpFlightTestOutputResult.NotReady);
            }

            try
            {
                publishTestResult(new CpFlightOutputTestResult
                {
                    Model = message.Model ?? string.Empty,
                    Name = message.Name ?? string.Empty,
                    ModuleId = message.ModuleId ?? string.Empty,
                    OutputId = message.DisplayId ?? string.Empty,
                    Result = result,
                });
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight window step result could not be sent to the dialog: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>Ends the output test of one panel: the LEDs it switched go back to what the config wanted. Never throws.</summary>
        public void Handle(CommandEndCpFlightOutputTest message)
        {
            if (message is null) return;

            try
            {
                endOutputTest(message.Model, message.Name, message.ModuleId);
            }
            catch (Exception ex)
            {
                Log.Instance.log($"CPFlight output test of {message.Model} {message.Name} could not be ended: {ex.Message}", LogSeverity.Error);
            }
        }

        /// <summary>
        /// Sends the dialog the guided capture checklist of a model or of a chained module, built from its device file. A model or module without a
        /// device file gets an empty list. A failure is logged and never thrown.
        /// </summary>
        public void Handle(CommandRequestCpFlightChecklist message)
        {
            if (message is null || string.IsNullOrWhiteSpace(message.Model)) return;

            try
            {
                var isModule = !string.IsNullOrEmpty(message.ModuleId);
                var device = isModule ? findModule(message.ModuleId) : findDevice(message.Model);
                var steps = CpFlightCaptureChecklist.Build(device, CpFlightFamilyCatalog.Checklist)
                    .Select(step => new CpFlightChecklistStepInfo
                    {
                        Kind = step.Kind.ToString(),
                        Label = step.Label,
                        DisplayId = step.DisplayId,
                        BeforeTest = step.BeforeTest.ToList(),
                        StartValue = step.StartValue,
                        Positions = step.Positions.ToList(),
                        Value = step.Value,
                        Count = step.Count,
                    })
                    .ToList();

                var outputSteps = CpFlightOutputTest.Build(device)
                    .Select(id => new CpFlightChecklistStepInfo { Kind = "Led", Label = id })
                    .ToList();

                var displaySteps = CpFlightDisplayTest.Build(device)
                    .Select(step => new CpFlightDisplayTestStepInfo { DisplayId = step.DisplayId, Label = step.Label, Value = step.Value, Prerequisites = step.Prerequisites.ToList() })
                    .ToList();

                publishChecklist(new CpFlightChecklistUpdate
                {
                    Model = message.Model,
                    ModuleId = message.ModuleId ?? string.Empty,
                    Steps = steps,
                    OutputSteps = outputSteps,
                    DisplaySteps = displaySteps,
                    WindowOutputs = CpFlightDisplayTest.SwitchableOutputs(device).ToList(),
                });
            }
            catch (Exception ex)
            {
                Log.Instance.log($"The CPFlight capture checklist for {message.Model} could not be built: {ex.Message}", LogSeverity.Error);
            }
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
                        Modules = state.Modules.Select(module => new CpFlightCaptureModuleInfo { Id = module.Id, Name = module.Name }).ToList(),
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

            var models = GetModelOptions();
            var problems = CpFlightEndpointList.Validate(message.Endpoints, GetConnectionsByModel(models), GetSidesByModel(models));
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

            // First the port list, because restarting the controllers publishes it.
            RefreshPorts();
            RestartControllers();
            TryPublishCurrentSettings(problems: []);
        }

        /// <summary>Stops listing the port of a new panel as an Arduino. A failure only leaves the old name in the list, so it is logged.</summary>
        private void RefreshPorts()
        {
            try
            {
                getExecutionManager()?.RefreshCpFlightPorts();
            }
            catch (Exception ex)
            {
                Log.Instance.log($"Failed to refresh the port list after a CPFlight settings change: {ex.Message}", LogSeverity.Error);
            }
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
                DefaultModel = CpFlightFamilyCatalog.DefaultModel,
                DefaultTcpPort = CpFlightEndpoint.DefaultTcpPort,
                DefaultConnectTimeoutSeconds = CpFlightEndpoint.DefaultConnectTimeoutSeconds,
                Ports = listPorts(),
                Problems = problems,
            });
        }

        /// <summary>
        /// The models that have a device description file, with the ways each can be connected. Falls back to the
        /// DefaultModel of the configuration file (USB only) when no device file was found. Without either file there is no
        /// model to offer, and the catalog problems in the log say why.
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

            var defaultModel = CpFlightFamilyCatalog.DefaultModel;
            if (options.Count == 0 && defaultModel.Length > 0)
            {
                options.Add(new CpFlightModelOption
                {
                    Model = defaultModel,
                    Label = defaultModel,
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
                Sides = CpFlightDeviceCatalog.FindSides(device.Model).Where(side => side.Cdu is not null)
                    .Select(side => new CpFlightSideOption(side.Cdu.Side.Id, side.Cdu.Side.Label)).ToList(),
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

        private static Dictionary<string, IReadOnlyList<string>> GetSidesByModel(List<CpFlightModelOption> options)
            => options.ToDictionary(option => option.Model, option => (IReadOnlyList<string>)option.Sides.Select(side => side.Id).ToList());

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
