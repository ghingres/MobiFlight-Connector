import {
  CpFlightConnectionType,
  CpFlightEndpoint,
  CpFlightFamilyOption,
  CpFlightModelOption,
  CpFlightSideOption,
} from "@/types/cpflight"

/** The highest TCP port number */
export const MAX_TCP_PORT = 65535

/** The shortest and longest connect timeout, in seconds; the backend checks the same range */
export const MIN_CONNECT_TIMEOUT_SECONDS = 1
export const MAX_CONNECT_TIMEOUT_SECONDS = 60

// The name becomes part of the controller serial that configs refer to, so it stays short and plain.
// These rules mirror CpFlightEndpointList.Validate in the backend, which checks again before saving.
const NAME_PATTERN = /^[A-Za-z0-9_-]{1,16}$/
// Windows names serial ports COM1, COM2, ...
const SERIAL_PORT_PATTERN = /^COM[0-9]{1,3}$/i

/** What is wrong with one panel; the dialog turns the code into a translated sentence */
export type CpFlightProblemCode =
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

export type CpFlightProblem = {
  /** Position of the panel in the list */
  index: number
  code: CpFlightProblemCode
}

/** True when the model can be connected that way; false for a model that is not in the list */
export const supportsConnection = (
  models: CpFlightModelOption[],
  model: string,
  type: CpFlightConnectionType,
): boolean =>
  models.find((option) => option.Model === model)?.Connections.includes(type) ??
  false

/** The sides a model can be used on; empty for a model without sides */
export const getSides = (
  models: CpFlightModelOption[],
  model: string,
): CpFlightSideOption[] =>
  models.find((option) => option.Model === model)?.Sides ?? []

/** The connection type to use for a model: the wanted one, or the first one the model has when it does not have that */
export const getUsableConnectionType = (
  models: CpFlightModelOption[],
  model: string,
  wanted: CpFlightConnectionType,
): CpFlightConnectionType => {
  const connections =
    models.find((option) => option.Model === model)?.Connections ?? []
  return connections.includes(wanted) ? wanted : (connections[0] ?? wanted)
}

/** The families of the models, in the order they first appear; the models without a family come together as one group with an empty id */
export const getFamilies = (
  models: CpFlightModelOption[],
): CpFlightFamilyOption[] => {
  const families: CpFlightFamilyOption[] = []
  models.forEach((option) => {
    if (!families.some((family) => family.Id === option.Family))
      families.push({ Id: option.Family, Label: option.FamilyLabel })
  })
  return families
}

/** The models of one family, in their listed order */
export const getModelsOfFamily = (
  models: CpFlightModelOption[],
  familyId: string,
): CpFlightModelOption[] =>
  models.filter((option) => option.Family === familyId)

/**
 * What the TCP/IP fields of the "add a panel" form hold after the model changed. A field the user has not touched
 * (empty, or still the suggestion of the previous model) takes the suggestion of the new model; a field the user typed
 * in stays as it is.
 */
export const getSuggestedConnection = (
  models: CpFlightModelOption[],
  previousModel: string,
  nextModel: string,
  current: { host: string; tcpPort: string },
  fallbackTcpPort: number,
): { host: string; tcpPort: string } => {
  const previous = models.find((option) => option.Model === previousModel)
  const next = models.find((option) => option.Model === nextModel)

  const previousHost = previous?.DefaultHost ?? ""
  const previousTcpPort = String(previous?.DefaultTcpPort ?? fallbackTcpPort)

  return {
    host:
      current.host === "" || current.host === previousHost
        ? (next?.DefaultHost ?? "")
        : current.host,
    tcpPort:
      current.tcpPort === "" || current.tcpPort === previousTcpPort
        ? String(next?.DefaultTcpPort ?? fallbackTcpPort)
        : current.tcpPort,
  }
}

/** The next free name ("1", "2", ...) among the panels of a model */
export const getNextEndpointName = (
  endpoints: CpFlightEndpoint[],
  model: string,
): string => {
  const usedNames = new Set(
    endpoints.filter((e) => e.Model === model).map((e) => e.Name),
  )
  let candidate = 1
  while (usedNames.has(String(candidate))) candidate++
  return String(candidate)
}

/** A new panel with the defaults for its connection type */
export const createEndpoint = (
  endpoints: CpFlightEndpoint[],
  model: string,
  type: CpFlightConnectionType,
  connection: {
    port?: string
    host?: string
    tcpPort: number
    connectTimeoutSeconds: number
  },
  side = "",
): CpFlightEndpoint => ({
  Name: getNextEndpointName(endpoints, model),
  Model: model,
  Type: type,
  Port: type === "Serial" ? (connection.port ?? "").trim().toUpperCase() : "",
  Host: type === "Tcp" ? (connection.host ?? "").trim() : "",
  TcpPort: connection.tcpPort,
  ConnectTimeoutSeconds: connection.connectTimeoutSeconds,
  Enabled: true,
  ...(side !== "" && { Side: side }),
})

/** The key that tells whether two panels would use the same port or address; null when the connection is not usable */
const getConnectionKey = (endpoint: CpFlightEndpoint): string | null => {
  if (endpoint.Type === "Serial") {
    const port = endpoint.Port.trim()
    return SERIAL_PORT_PATTERN.test(port) ? port.toUpperCase() : null
  }
  const host = endpoint.Host.trim()
  const hasUsableHost = host.length > 0 && !/\s/.test(host)
  const hasUsablePort =
    Number.isInteger(endpoint.TcpPort) &&
    endpoint.TcpPort >= 1 &&
    endpoint.TcpPort <= MAX_TCP_PORT
  return hasUsableHost && hasUsablePort
    ? `${host.toLowerCase()}:${endpoint.TcpPort}`
    : null
}

/** Checks the whole list the way the backend does, so the dialog can show the problem before Apply */
export const getEndpointProblems = (
  endpoints: CpFlightEndpoint[],
  models: CpFlightModelOption[],
): CpFlightProblem[] => {
  const problems: CpFlightProblem[] = []
  const seenControllerNames = new Set<string>()
  const seenConnections = new Set<string>()

  endpoints.forEach((endpoint, index) => {
    if (!NAME_PATTERN.test(endpoint.Name))
      problems.push({ index, code: "NameInvalid" })

    const isKnownModel = models.some(
      (option) => option.Model === endpoint.Model,
    )
    if (!isKnownModel) problems.push({ index, code: "ModelUnknown" })
    else if (!supportsConnection(models, endpoint.Model, endpoint.Type))
      problems.push({ index, code: "ConnectionNotSupported" })

    // No side is fine: it means the first one
    const hasKnownSide = getSides(models, endpoint.Model).some(
      (side) => side.Id === endpoint.Side,
    )
    if (endpoint.Side && !hasKnownSide)
      problems.push({ index, code: "SideInvalid" })

    const controllerName = `${endpoint.Model}|${endpoint.Name}`.toLowerCase()
    if (seenControllerNames.has(controllerName))
      problems.push({ index, code: "NameInUse" })
    seenControllerNames.add(controllerName)

    if (endpoint.Type === "Serial") {
      if (!SERIAL_PORT_PATTERN.test(endpoint.Port.trim()))
        problems.push({ index, code: "PortInvalid" })
    } else {
      const host = endpoint.Host.trim()
      if (host.length === 0 || /\s/.test(host))
        problems.push({ index, code: "HostMissing" })
      if (
        !Number.isInteger(endpoint.TcpPort) ||
        endpoint.TcpPort < 1 ||
        endpoint.TcpPort > MAX_TCP_PORT
      )
        problems.push({ index, code: "TcpPortInvalid" })
      if (
        !Number.isInteger(endpoint.ConnectTimeoutSeconds) ||
        endpoint.ConnectTimeoutSeconds < MIN_CONNECT_TIMEOUT_SECONDS ||
        endpoint.ConnectTimeoutSeconds > MAX_CONNECT_TIMEOUT_SECONDS
      )
        problems.push({ index, code: "TimeoutInvalid" })
    }

    const connectionKey = getConnectionKey(endpoint)
    if (connectionKey !== null) {
      if (seenConnections.has(connectionKey))
        problems.push({ index, code: "ConnectionInUse" })
      seenConnections.add(connectionKey)
    }
  })

  return problems
}

/** True when two lists describe the same panels and the same switch, so Apply has nothing to do */
export const isSameSettings = (
  a: { Endpoints: CpFlightEndpoint[]; AutoDetect: boolean },
  b: { Endpoints: CpFlightEndpoint[]; AutoDetect: boolean },
): boolean => JSON.stringify(a) === JSON.stringify(b)
