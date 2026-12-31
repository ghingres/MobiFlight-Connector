// The CPFlight panels and the settings around them, as the backend stores and sends them

/** How a panel is connected: a USB serial port or an Ethernet address */
export type CpFlightConnectionType = "Serial" | "Tcp"

/** One CPFlight panel the user added */
export interface CpFlightEndpoint {
  /** Short unique name, part of the controller serial (JS-CPFLIGHT-<model>-<name>) */
  Name: string
  Model: string
  Type: CpFlightConnectionType
  /** Serial: the COM port, e.g. "COM5" */
  Port: string
  /** Tcp: host name or IPv4 address */
  Host: string
  /** Tcp: the TCP port */
  TcpPort: number
  /** Tcp: seconds to wait for the connection before giving up (1 to 60) */
  ConnectTimeoutSeconds: number
  Enabled: boolean
  /**
   * True while MobiFlight records everything this panel sends and receives in a capture file.
   * Absent counts as false (the backend does not store it while off).
   */
  CaptureTraffic?: boolean
  /** The side a CDU is used on; absent means the first side of the model (or a model without sides) */
  Side?: string
}

/** A serial port of this PC that can be picked for a panel */
export interface CpFlightPortOption {
  PortName: string
  /** True when the port looks like a CPFlight panel (FTDI USB serial chip) */
  IsCandidate: boolean
}

/** A panel model that can be added, and the ways it can be connected */
export interface CpFlightModelOption {
  /** The model name the panel reports, e.g. "MCP737PRO"; stored in the endpoint */
  Model: string
  /** Human-readable name from the device file */
  Label: string
  /** How the model can be connected: "Serial" (USB) and/or "Tcp" (Ethernet) */
  Connections: CpFlightConnectionType[]
  /** The family the model belongs to in the family catalogue, e.g. "MCP"; empty when the catalogue does not list it */
  Family: string
  /** The family's name for the picker, e.g. "Mode control panel (MCP)"; empty when the model has no family */
  FamilyLabel: string
  /** The address a new TCP/IP panel of this model starts with; empty when the device uses DHCP or has no TCP/IP */
  DefaultHost: string
  /** The TCP port a new TCP/IP panel of this model starts with */
  DefaultTcpPort: number
  /** The sides the model can be used on, the default one first; absent or empty for a model without sides */
  Sides?: CpFlightSideOption[]
}

/** A side a CDU can be used on */
export interface CpFlightSideOption {
  /** Stored in the endpoint, e.g. "FO" */
  Id: string
  /** The English name from the device file; the dialog translates the known ids */
  Label: string
}

/** A group of models in the "add a panel" form; Id is empty for the models the family catalogue does not list */
export interface CpFlightFamilyOption {
  Id: string
  Label: string
}

/**
 * What the backend found wrong with the settings the user tried to apply. The dialog looks the translation up under
 * ControllerManagement.CpFlight.Problems.<Code>; the names match CpFlightProblemCode in the backend.
 */
export type CpFlightBackendProblemCode =
  | "EntryEmpty"
  | "NameInvalid"
  | "ModelUnknown"
  | "ConnectionNotSupported"
  | "SideInvalid"
  | "NameInUse"
  | "PortInvalid"
  | "HostMissing"
  | "TcpPortInvalid"
  | "TimeoutInvalid"
  | "ConnectionInUse"
  | "ListMissing"
  | "SaveFailed"

/** One problem the backend reported */
export interface CpFlightBackendProblem {
  Code: CpFlightBackendProblemCode
  /** The panel the problem belongs to; null when it belongs to the whole list */
  Name: string | null
  /** Technical text for the few problems that carry one (why a save failed); null otherwise */
  Detail: string | null
}

/** What the CPFlight dialog needs, sent by the backend */
export interface CpFlightSettingsUpdate {
  Endpoints: CpFlightEndpoint[]
  AutoDetect: boolean
  /** The models that can be added, with the connections each supports */
  Models: CpFlightModelOption[]
  /** The model the form for a new panel starts with; empty when unknown */
  DefaultModel: string
  /** The TCP port suggested for a new TCP/IP panel */
  DefaultTcpPort: number
  /** The connect timeout (seconds) suggested for a new TCP/IP panel */
  DefaultConnectTimeoutSeconds: number
  Ports: CpFlightPortOption[]
  /** Why the last update was refused; empty when it was accepted */
  Problems: CpFlightBackendProblem[]
}

/** The capture of one running CPFlight panel */
export interface CpFlightCaptureStatus {
  Model: string
  Name: string
  /** True while the capture file is written; false once it stopped (size limit, disk error) */
  IsActive: boolean
  /** The file name without its folder */
  FileName: string
  /** The modules connected to the panel; each has a guided checklist of its own */
  Modules?: CpFlightCaptureModule[]
}

/** A module chained to a capturing panel, e.g. an EFIS or a radio */
export interface CpFlightCaptureModule {
  /** e.g. "EFI1"; sent back with the commands for the module */
  Id: string
  /** The name in MobiFlight, e.g. "CPFlight EFIS737 CAPT" */
  Name: string
}

/** One step of the guided capture checklist */
export interface CpFlightChecklistStep {
  /** What the control is; the dialog words the instruction from it */
  Kind:
    | "Button"
    | "Switch"
    | "Knob"
    | "HoldButton"
    | "Selector"
    | "StepKnob"
    | "StepKnobFast"
    | "NumberKnob"
    | "RangeKnob"
    | "RangeKnobWithOff"
    | "Value"
    | "Led"
  /** The name of the control, e.g. "HDG SEL" */
  Label: string
  /** Knob steps: the id of the window in the device file, sent back to prepare it */
  DisplayId?: string
  /** Knob steps: the outputs MobiFlight switches on when the step starts, e.g. the V/S window and LED */
  BeforeTest?: string[]
  /** Knob steps: the value MobiFlight writes to the window when the step starts */
  StartValue?: string
  /** Selector steps: the names of the positions */
  Positions?: string[]
  /** Value steps: the value to set, e.g. "110.30"; empty when any value will do */
  Value?: string
  /** How many clicks to turn, or how many seconds to hold */
  Count?: number
}

/** The guided capture checklist of one model; empty when the model has no device file */
export interface CpFlightChecklistUpdate {
  Model: string
  /** The module the steps belong to; empty for the panel itself */
  ModuleId?: string
  Steps: CpFlightChecklistStep[]
  /** The plain LEDs the guided output test may switch, in file order (Kind "Led", Label is the output id) */
  OutputSteps: CpFlightChecklistStep[]
  /** The values the output test shows in the seven-segment windows, in file order */
  DisplaySteps: CpFlightDisplayTestStep[]
  /** The outputs the capture card may switch on or off for an input capture, each once */
  WindowOutputs?: string[]
}

/** One value the output test shows in one seven-segment window */
export interface CpFlightDisplayTestStep {
  /** The id of the display in the device file, for example "LCD HEADING" */
  DisplayId: string
  /** The label of the window, for example "HEADING" */
  Label: string
  /** The value shown, for example "188". Sent back unchanged to show it */
  Value: string
  /** The ids of the outputs the test sets first so the window can show the value, for example "V/S WINDOW" */
  Prerequisites: string[]
}

/** The answer to a request to switch an output for the guided output test */
export interface CpFlightOutputTestResult {
  Model: string
  Name: string
  /** The module the request was for; empty for the panel itself */
  ModuleId?: string
  OutputId: string
  /** "Ok", or why it was refused: "ConfigRunning", "NoPanel", "NotReady" or "NotAllowed" */
  Result: string
}

/** Which CPFlight panels are capturing right now; panels that do not capture are not listed */
export interface CpFlightCaptureUpdate {
  Captures: CpFlightCaptureStatus[]
}
