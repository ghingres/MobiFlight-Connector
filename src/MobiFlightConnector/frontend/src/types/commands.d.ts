import Settings from "./settings"
import { CpFlightEndpoint } from "./cpflight"

// FrontendMessages are messages
// that are sent from the frontend to the backend
export type CommandMessageKey =
  | "ConfigEdit"
  | "CommandConfigContextMenu"
  | "CommandFileContextMenu"
  | "CommandConfigBulkAction"
  | "CommandUpdateConfigItem"
  | "CommandAddConfigItem"
  | "CommandResortConfigItem"
  | "CommandAddConfigFile"
  | "CommandMainMenu"
  | "CommandProjectToolbar"
  | "CommandDiscardChanges"
  | "CommandOpenLinkInBrowser"
  | "CommandControllerBindingsUpdate"
  | "CommandUserAuthentication"
  | "CommandFrontendState"
  | "CommandScanForInput"
  | "CommandRefreshPresets"
  | "CommandShutdown"
  | "CommandUpdateSettings"
  | "CommandUpdateControllerSettings"
  | "CommandControllerAction"
  | "CommandUndoConfigList"
  | "CommandStepperCalibration"
  | "CommandLcdDisplayPreview"
  | "CommandWatchController"
  | "CommandRemoveController"
  | "CommandRequestCpFlightSettings"
  | "CommandUpdateCpFlightSettings"
  | "CommandClearCpFlightValues"
  | "CommandAddCpFlightCaptureMark"
  | "CommandOpenCpFlightCaptureFolder"
  | "CommandRequestCpFlightCaptures"
  | "CommandRequestCpFlightChecklist"
  | "CommandResetCpFlightPanel"
  | "CommandSetCpFlightTestOutput"
  | "CommandPrepareCpFlightWindow"
  | "CommandEndCpFlightOutputTest"

export type CommandMessage =
  | CommandConfigContextMenu
  | CommandFileContextMenu
  | CommandConfigBulkAction
  | CommandUpdateConfigItem
  | CommandAddConfigItem
  | CommandResortConfigItem
  | CommandActiveConfigFile
  | CommandAddConfigFile
  | CommandMainMenu
  | CommandProjectToolbar
  | CommandDiscardChanges
  | CommandOpenLinkInBrowser
  | CommandControllerBindingsUpdate
  | CommandUserAuthentication
  | CommandFrontendState
  | CommandScanForInput
  | CommandRefreshPresets
  | CommandShutdown
  | CommandUpdateSettings
  | CommandUpdateControllerSettings
  | CommandControllerAction
  | CommandUndoConfigList
  | CommandStepperCalibration
  | CommandLcdDisplayPreview
  | CommandWatchController
  | CommandRemoveController
  | CommandRequestCpFlightSettings
  | CommandUpdateCpFlightSettings
  | CommandClearCpFlightValues
  | CommandAddCpFlightCaptureMark
  | CommandOpenCpFlightCaptureFolder
  | CommandRequestCpFlightCaptures
  | CommandRequestCpFlightChecklist
  | CommandResetCpFlightPanel
  | CommandSetCpFlightTestOutput
  | CommandPrepareCpFlightWindow
  | CommandEndCpFlightOutputTest

export interface CommandMessageBase {
  key: CommandMessageKey
}

// EditConfigMessage
// is sent to the backend
// when a config item shall be edited
export interface CommandConfigContextMenu extends CommandMessageBase {
  key: "CommandConfigContextMenu"
  payload: {
    action: "delete" | "duplicate" | "test" | "testStart" | "testStop"
    item: IConfigItem
  }
}

// EditConfigMessage
// is sent to the backend
// when a config item shall be edited
export interface CommandConfigBulkAction extends CommandMessageBase {
  key: "CommandConfigBulkAction"
  payload: {
    action: "delete" | "toggle"
    items: IConfigItem[]
  }
}

// CommandUpdateConfigItem
// Update basic properties of a config item
// Active, Name
export interface CommandUpdateConfigItem extends CommandMessageBase {
  key: "CommandUpdateConfigItem"
  payload: {
    item: IConfigItem
    change?: "rename" | "toggle"
  }
}

// CommandUpdateConfigItem
// Update basic properties of a config item
// Active, Name
export interface CommandAddConfigItem extends CommandMessageBase {
  key: "CommandAddConfigItem"
  payload: {
    name: string
    type: ConfigItemType
    // GUID of the config the new config is inserted after,
    // it is added at the end of the list if not set
    insertAfterGuid?: string
  }
}

export interface CommandResortConfigItem extends CommandMessageBase {
  key: "CommandResortConfigItem"
  payload: {
    items: IConfigItem[]
    newIndex: number
    sourceFileIndex?: number
    targetFileIndex?: number
  }
}

export interface CommandActiveConfigFile extends CommandMessageBase {
  key: "CommandActiveConfigFile"
  payload: {
    index: number
  }
}

// CommandAddConfigFile
// Add a new or existing config file to the project
export interface CommandAddConfigFile extends CommandMessageBase {
  key: "CommandAddConfigFile"
  payload: {
    type: "create" | "merge"
    label?: string
  }
}

// EditConfigMessage
// is sent to the backend
// when a config item shall be edited
export interface CommandFileContextMenu extends CommandMessageBase {
  key: "CommandFileContextMenu"
  payload: {
    action: "rename" | "remove" | "export" | "moveLeft" | "moveRight" | "move"
    index: number
    file: ConfigFile
    // used by "move"
    targetIndex?: number
  }
}

export interface CommandShutdown extends CommandMessageBase {
  key: "CommandShutdown"
  payload: {
    action: "discardChanges" | "saveChanges"
  }
}

export type CommandMainMenuPayload = {
  action:
    | "file.new"
    | "file.open"
    | "file.save"
    | "file.saveas"
    | "file.exit"
    | "file.recent"
    | "file.reload"
    | "project.edit"
    | "extras.hubhop.download"
    | "extras.msfs.reinstall"
    | "extras.copylogs"
    | "extras.serials"
    | "extras.settings"
    | "view.zoom.in"
    | "view.zoom.out"
    | "view.zoom.reset"
    | "view.log.toggle"
    | "help.docs"
    | "help.checkforupdate"
    | "help.discord"
    | "help.youtube"
    | "help.hubhop"
    | "help.about"
    | "help.releasenotes"
    | "help.donate"
    // virtual menu actions
    | "virtual.recent.remove"
  index?: number
  options?: {
    project?: ProjectInfo
    filePath?: string
    /** The controller to select in the classic controller settings ("extras.serials") */
    serial?: string
  }
}

export interface CommandMainMenu extends CommandMessageBase {
  key: "CommandMainMenu"
  payload: CommandMainMenuPayload
}

export type CommandProjectToolbarPayload = {
  action: "run" | "test" | "stop" | "toggleAutoRun" | "rename"
  value?: string
}

export interface CommandProjectToolbar extends CommandMessageBase {
  key: "CommandProjectToolbar"
  payload: CommandProjectToolbarPayload
}

export interface CommandDiscardChanges extends CommandMessageBase {
  key: "CommandDiscardChanges"
  payload: {
    project: Project
  }
}

export interface CommandOpenLinkInBrowser extends CommandMessageBase {
  key: "CommandOpenLinkInBrowser"
  payload: {
    url: string
  }
}

export interface CommandControllerBindingsUpdate extends CommandMessageBase {
  key: "CommandControllerBindingsUpdate"
  payload: {
    bindings: ControllerBinding[]
  }
}

export interface CommandUserAuthentication extends CommandMessageBase {
  key: "CommandUserAuthentication"
  payload: {
    flow: "login" | "logout"
    state: "started" | "success" | "cancelled" | "error"
    url?: string
  }
}

export interface CommandFrontendState extends CommandMessageBase {
  key: "CommandFrontendState"
  payload: {
    route: string
    state: "ready" | "loading" | "error"
    message?: string
  }
}

export interface CommandScanForInput extends CommandMessageBase {
  key: "CommandScanForInput"
  payload: {
    isScanning: boolean
  }
}

export interface CommandRefreshPresets extends CommandMessageBase {
  key: "CommandRefreshPresets"
  payload: {
    type: "prosim" | "vjoy"
  }
}

export interface CommandUpdateSettings extends CommandMessageBase {
  key: "CommandUpdateSettings"
  payload: {
    Settings: Partial<Settings>
  }
}

export interface CommandUpdateControllerSettings extends CommandMessageBase {
  key: "CommandUpdateControllerSettings"
  payload: {
    Serial: string
    Enabled: boolean
  }
}

// CommandRequestCpFlightSettings
// asks the backend for the CPFlight settings and a fresh list of serial ports;
// the answer is a CpFlightSettingsUpdate message
export interface CommandRequestCpFlightSettings extends CommandMessageBase {
  key: "CommandRequestCpFlightSettings"
  payload: Record<string, never>
}

// CommandClearCpFlightValues
// empties the values the CPFlight panels reported at their offsets (radio frequencies and so on);
// takes effect at once and needs no Apply, the panels send new values as they change
export interface CommandClearCpFlightValues extends CommandMessageBase {
  key: "CommandClearCpFlightValues"
  payload: Record<string, never>
}

// CommandAddCpFlightCaptureMark
// writes a note to the capture file of one panel, e.g. "turned the NAV1 standby knob right three clicks";
// takes effect at once and needs no Apply
export interface CommandAddCpFlightCaptureMark extends CommandMessageBase {
  key: "CommandAddCpFlightCaptureMark"
  payload: {
    Model: string
    Name: string
    Text: string
  }
}

// CommandOpenCpFlightCaptureFolder
// opens the folder with the capture files in the file explorer
export interface CommandOpenCpFlightCaptureFolder extends CommandMessageBase {
  key: "CommandOpenCpFlightCaptureFolder"
  payload: Record<string, never>
}

// CommandResetCpFlightPanel
// ends the session of one panel (K999) and starts it again; the rest of MobiFlight keeps running
export interface CommandResetCpFlightPanel extends CommandMessageBase {
  key: "CommandResetCpFlightPanel"
  payload: {
    Model: string
    Name: string
  }
}

// CommandSetCpFlightTestOutput
// switches one LED of a panel for the guided output test, shows a test value in a window, or (LeaveAsIs) switches
// an output a window names in its BeforeTest or AfterTest list; refused while a config runs.
// The answer is a CpFlightOutputTestResult message
export interface CommandSetCpFlightTestOutput extends CommandMessageBase {
  key: "CommandSetCpFlightTestOutput"
  payload: {
    Model: string
    Name: string
    /** The module chained to the panel, e.g. "EFI1"; left out for the panel itself */
    ModuleId?: string
    /** The id of the LED output, or of the display for a window */
    OutputId: string
    On: boolean
    /** Set for a seven-segment window only: the test value to show in it */
    Value?: string
    /** True for the window switches of an input capture: the output stays as it is when the output test ends */
    LeaveAsIs?: boolean
  }
}

// CommandPrepareCpFlightWindow
// prepares (BeforeTest outputs and StartValue) or clears (AfterTest outputs) one window for a capture step;
// refused while a config runs. The answer is a CpFlightOutputTestResult message
export interface CommandPrepareCpFlightWindow extends CommandMessageBase {
  key: "CommandPrepareCpFlightWindow"
  payload: {
    Model: string
    Name: string
    /** The module chained to the panel, e.g. "EFI1"; left out for the panel itself */
    ModuleId?: string
    /** The id of the display in the device file, e.g. "LCD VERTICAL SPEED" */
    DisplayId: string
    Prepare: boolean
  }
}

// CommandEndCpFlightOutputTest
// ends the output test of a panel: the LEDs it switched go back to what the config wanted
export interface CommandEndCpFlightOutputTest extends CommandMessageBase {
  key: "CommandEndCpFlightOutputTest"
  payload: {
    Model: string
    Name: string
    /** The module chained to the panel, e.g. "EFI1"; left out for the panel itself */
    ModuleId?: string
  }
}

// CommandRequestCpFlightChecklist
// asks for the guided capture checklist of a panel model; the answer is a CpFlightChecklistUpdate message
export interface CommandRequestCpFlightChecklist extends CommandMessageBase {
  key: "CommandRequestCpFlightChecklist"
  payload: {
    Model: string
    /** The module chained to the panel, e.g. "EFI1"; left out for the panel itself */
    ModuleId?: string
  }
}

// CommandRequestCpFlightCaptures
// asks which panels are capturing right now; the answer is a CpFlightCaptureUpdate message
export interface CommandRequestCpFlightCaptures extends CommandMessageBase {
  key: "CommandRequestCpFlightCaptures"
  payload: Record<string, never>
}

// CommandUpdateCpFlightSettings
// replaces the whole list of CPFlight panels and the auto-detect switch
export interface CommandUpdateCpFlightSettings extends CommandMessageBase {
  key: "CommandUpdateCpFlightSettings"
  payload: {
    Endpoints: CpFlightEndpoint[]
    AutoDetect: boolean
  }
}

// an action on a single controller, identified by its serial
export interface CommandControllerAction extends CommandMessageBase {
  key: "CommandControllerAction"
  payload:
    | {
        action: "updateFirmware" | "removeFirmware" | "retryFirmwareJob"
        serial: string
      }
    | {
        action: "installFirmware"
        serial: string
        /** The MobiFlight type of the firmware to install, e.g. "MobiFlight Mega" */
        mobiFlightType: string
        /**
         * The device configuration to upload after the firmware, as the board definition lists it;
         * missing to build your own
         */
        deviceConfig?: string
      }
}

export interface CommandStepperCalibration extends CommandMessageBase {
  key: "CommandStepperCalibration"
  payload: {
    controller: Partial<Controller>
    stepper: Partial<StepperConfig>
    action: "move" | "home"
    steps?: number
  }
}

export interface CommandUndoConfigList extends CommandMessageBase {
  key: "CommandUndoConfigList"
  payload: {
    steps?: number
  }
}

// CommandLcdDisplayPreview
// is sent to the backend with the current draft of an LCD config item
// the backend answers with an LcdDisplayPreview message
export interface CommandLcdDisplayPreview extends CommandMessageBase {
  key: "CommandLcdDisplayPreview"
  payload: {
    item: IConfigItem
  }
}

// CommandWatchController
// is sent by the controller details: the backend sends the input events
// of this controller as InputEvent messages; an empty serial stops it
export interface CommandWatchController extends CommandMessageBase {
  key: "CommandWatchController"
  payload: {
    serial: string
  }
}

// CommandRemoveController
// forgets a controller that is not available anymore, with its name and settings
export interface CommandRemoveController extends CommandMessageBase {
  key: "CommandRemoveController"
  payload: {
    Serial: string
  }
}
