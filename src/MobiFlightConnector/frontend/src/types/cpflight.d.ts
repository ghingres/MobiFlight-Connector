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
  /** The TCP port suggested for a new TCP/IP panel */
  DefaultTcpPort: number
  /** The connect timeout (seconds) suggested for a new TCP/IP panel */
  DefaultConnectTimeoutSeconds: number
  Ports: CpFlightPortOption[]
  /** Why the last update was refused; empty when it was accepted */
  Problems: CpFlightBackendProblem[]
}
