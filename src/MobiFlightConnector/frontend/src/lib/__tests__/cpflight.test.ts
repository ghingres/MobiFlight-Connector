import { describe, expect, it } from "vitest"
import {
  createEndpoint,
  getEndpointProblems,
  getFamilies,
  getModelsOfFamily,
  getNextEndpointName,
  getSides,
  getSuggestedConnection,
  getUsableConnectionType,
  isSameSettings,
  supportsConnection,
} from "@/lib/cpflight"
import { CpFlightEndpoint, CpFlightModelOption } from "@/types/cpflight"

// The EL and NG connect by USB only; the PRO can use USB or TCP/IP
const mcpFamily = { Family: "MCP", FamilyLabel: "Mode control panel (MCP)" }
const models: CpFlightModelOption[] = [
  {
    Model: "MCP737EL",
    Label: "MCP737EL",
    Connections: ["Serial"],
    ...mcpFamily,
    DefaultHost: "",
    DefaultTcpPort: 4500,
  },
  {
    Model: "MCP737NG",
    Label: "MCP737NG",
    Connections: ["Serial"],
    ...mcpFamily,
    DefaultHost: "",
    DefaultTcpPort: 4500,
  },
  {
    Model: "MCP737PRO",
    Label: "MCP737PRO",
    Connections: ["Serial", "Tcp"],
    ...mcpFamily,
    DefaultHost: "192.168.1.40",
    DefaultTcpPort: 4500,
  },
]

const serialEndpoint = (
  name: string,
  port: string,
  overrides: Partial<CpFlightEndpoint> = {},
): CpFlightEndpoint => ({
  Name: name,
  Model: "MCP737EL",
  Type: "Serial",
  Port: port,
  Host: "",
  TcpPort: 4500,
  ConnectTimeoutSeconds: 5,
  Enabled: true,
  ...overrides,
})

const tcpEndpoint = (
  name: string,
  host: string,
  tcpPort: number,
  overrides: Partial<CpFlightEndpoint> = {},
): CpFlightEndpoint => ({
  Name: name,
  Model: "MCP737PRO",
  Type: "Tcp",
  Port: "",
  Host: host,
  TcpPort: tcpPort,
  ConnectTimeoutSeconds: 5,
  Enabled: true,
  ...overrides,
})

describe("getNextEndpointName", () => {
  it("should return 1 when the list is empty", () => {
    // Arrange
    const endpoints: CpFlightEndpoint[] = []

    // Act
    const name = getNextEndpointName(endpoints, "MCP737EL")

    // Assert
    expect(name).toBe("1")
  })

  it("should return the first free number when a name in the middle is missing", () => {
    // Arrange
    const endpoints = [serialEndpoint("1", "COM5"), serialEndpoint("3", "COM7")]

    // Act
    const name = getNextEndpointName(endpoints, "MCP737EL")

    // Assert
    expect(name).toBe("2")
  })
})

describe("createEndpoint", () => {
  it("should keep only the port and upper-case it when the panel is serial", () => {
    // Arrange
    const connection = {
      port: " com5 ",
      host: "ignored",
      tcpPort: 4500,
      connectTimeoutSeconds: 5,
    }

    // Act
    const endpoint = createEndpoint([], "MCP737EL", "Serial", connection)

    // Assert
    expect(endpoint.Port).toBe("COM5")
    expect(endpoint.Host).toBe("")
    expect(endpoint.Enabled).toBe(true)
  })

  it("should keep only the host and the port number when the panel is TCP/IP", () => {
    // Arrange
    const connection = {
      port: "COM5",
      host: " 192.168.1.40 ",
      tcpPort: 4500,
      connectTimeoutSeconds: 12,
    }

    // Act
    const endpoint = createEndpoint([], "MCP737EL", "Tcp", connection)

    // Assert
    expect(endpoint.Port).toBe("")
    expect(endpoint.Host).toBe("192.168.1.40")
    expect(endpoint.TcpPort).toBe(4500)
    expect(endpoint.ConnectTimeoutSeconds).toBe(12)
  })
})

describe("getEndpointProblems", () => {
  it("should report nothing when serial and TCP/IP panels are valid", () => {
    // Arrange
    const endpoints = [
      serialEndpoint("1", "COM5"),
      tcpEndpoint("2", "192.168.1.40", 4500),
    ]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([])
  })

  it("should report an invalid port when the serial port is not a COM port", () => {
    // Arrange
    const endpoints = [serialEndpoint("1", "tty0")]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([{ index: 0, code: "PortInvalid" }])
  })

  it("should report the second panel when two panels use the same COM port", () => {
    // Arrange
    const endpoints = [serialEndpoint("1", "COM5"), serialEndpoint("2", "com5")]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([{ index: 1, code: "ConnectionInUse" }])
  })

  it("should report the second panel when two panels use the same host and port", () => {
    // Arrange
    const endpoints = [
      tcpEndpoint("1", "Panel.local", 4500),
      tcpEndpoint("2", "panel.LOCAL", 4500),
    ]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([{ index: 1, code: "ConnectionInUse" }])
  })

  it("should accept the same host when the TCP port differs", () => {
    // Arrange
    const endpoints = [
      tcpEndpoint("1", "192.168.1.40", 4500),
      tcpEndpoint("2", "192.168.1.40", 6000),
    ]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([])
  })

  it.each([0, 65536, 4500.5])(
    "should report an invalid TCP port when the port is %s",
    (tcpPort) => {
      // Arrange
      const endpoints = [tcpEndpoint("1", "192.168.1.40", tcpPort)]

      // Act
      const problems = getEndpointProblems(endpoints, models)

      // Assert
      expect(problems).toEqual([{ index: 0, code: "TcpPortInvalid" }])
    },
  )

  it("should report a missing host when the host is blank", () => {
    // Arrange
    const endpoints = [tcpEndpoint("1", "   ", 4500)]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([{ index: 0, code: "HostMissing" }])
  })

  it("should report a duplicate name when two panels of one model share a name", () => {
    // Arrange
    const endpoints = [serialEndpoint("1", "COM5"), serialEndpoint("1", "COM7")]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([{ index: 1, code: "NameInUse" }])
  })

  it("should report an unknown model when no device file describes it", () => {
    // Arrange
    const endpoints = [serialEndpoint("1", "COM5", { Model: "CDU737PRO" })]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([{ index: 0, code: "ModelUnknown" }])
  })
})

describe("getEndpointProblems and the connection of a model", () => {
  it.each(["MCP737EL", "MCP737NG"])(
    "should report the connection when the %s uses TCP/IP",
    (model) => {
      // Arrange
      const endpoints = [
        tcpEndpoint("1", "192.168.1.40", 4500, { Model: model }),
      ]

      // Act
      const problems = getEndpointProblems(endpoints, models)

      // Assert
      expect(problems).toEqual([{ index: 0, code: "ConnectionNotSupported" }])
    },
  )

  it.each<[string, "Serial" | "Tcp"]>([
    ["MCP737EL", "Serial"],
    ["MCP737NG", "Serial"],
    ["MCP737PRO", "Serial"],
    ["MCP737PRO", "Tcp"],
  ])("should accept the %s connected by %s", (model, type) => {
    // Arrange
    const endpoints = [
      type === "Serial"
        ? serialEndpoint("1", "COM5", { Model: model })
        : tcpEndpoint("1", "192.168.1.40", 4500, { Model: model }),
    ]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([])
  })

  it("should report only the unknown model when the model is not in the list", () => {
    // Arrange
    const endpoints = [
      tcpEndpoint("1", "192.168.1.40", 4500, { Model: "CDU737PRO" }),
    ]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([{ index: 0, code: "ModelUnknown" }])
  })
})

describe("getEndpointProblems and the connect timeout", () => {
  it.each([1, 5, 60])("should accept a timeout of %s seconds", (seconds) => {
    // Arrange
    const endpoints = [
      tcpEndpoint("1", "192.168.1.40", 4500, {
        ConnectTimeoutSeconds: seconds,
      }),
    ]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([])
  })

  it.each([0, -1, 61, 2.5])(
    "should report an invalid timeout when it is %s seconds",
    (seconds) => {
      // Arrange
      const endpoints = [
        tcpEndpoint("1", "192.168.1.40", 4500, {
          ConnectTimeoutSeconds: seconds,
        }),
      ]

      // Act
      const problems = getEndpointProblems(endpoints, models)

      // Assert
      expect(problems).toEqual([{ index: 0, code: "TimeoutInvalid" }])
    },
  )

  it("should ignore the timeout when the panel is serial", () => {
    // Arrange
    const endpoints = [
      serialEndpoint("1", "COM5", { ConnectTimeoutSeconds: 0 }),
    ]

    // Act
    const problems = getEndpointProblems(endpoints, models)

    // Assert
    expect(problems).toEqual([])
  })
})

describe("supportsConnection", () => {
  it.each<[string, "Serial" | "Tcp", boolean]>([
    ["MCP737EL", "Serial", true],
    ["MCP737EL", "Tcp", false],
    ["MCP737NG", "Tcp", false],
    ["MCP737PRO", "Tcp", true],
    ["CDU737PRO", "Serial", false],
  ])("should answer %s %s with %s", (model, type, expected) => {
    // Arrange
    // Act
    const supported = supportsConnection(models, model, type)

    // Assert
    expect(supported).toBe(expected)
  })
})

describe("isSameSettings", () => {
  it("should be true when nothing changed", () => {
    // Arrange
    const settings = {
      Endpoints: [serialEndpoint("1", "COM5")],
      AutoDetect: false,
    }

    // Act
    const same = isSameSettings(settings, structuredClone(settings))

    // Assert
    expect(same).toBe(true)
  })

  it("should be false when the auto-detect switch changed", () => {
    // Arrange
    const before = {
      Endpoints: [serialEndpoint("1", "COM5")],
      AutoDetect: false,
    }
    const after = { ...structuredClone(before), AutoDetect: true }

    // Act
    const same = isSameSettings(before, after)

    // Assert
    expect(same).toBe(false)
  })
})

// A second family and a model that the catalogue does not list, for the picker and the suggestions
const otherModels: CpFlightModelOption[] = [
  ...models,
  {
    Model: "CDU1",
    Label: "CDU1",
    Connections: ["Tcp"],
    Family: "CDU",
    FamilyLabel: "Control display unit",
    DefaultHost: "",
    DefaultTcpPort: 6000,
  },
  {
    Model: "HOMEMADE",
    Label: "My own panel",
    Connections: ["Serial"],
    Family: "",
    FamilyLabel: "",
    DefaultHost: "",
    DefaultTcpPort: 4500,
  },
]

const cduSides = [
  { Id: "CAPT", Label: "Captain" },
  { Id: "FO", Label: "First officer" },
]
const cduModels: CpFlightModelOption[] = otherModels.map((model) =>
  model.Model === "CDU1" ? { ...model, Sides: cduSides } : model,
)
const cduConnection = {
  host: "192.168.1.50",
  tcpPort: 6000,
  connectTimeoutSeconds: 5,
}

describe("sides", () => {
  it("lists the sides of a model, and none for a model without them", () => {
    expect(getSides(cduModels, "CDU1")).toEqual(cduSides)
    expect(getSides(cduModels, "MCP737EL")).toEqual([])
    expect(getSides(cduModels, "UNKNOWN")).toEqual([])
  })

  it("stores the side only when there is one", () => {
    const cdu = createEndpoint([], "CDU1", "Tcp", cduConnection, "FO")
    const mcp = createEndpoint([], "MCP737PRO", "Tcp", cduConnection)

    expect(cdu.Side).toBe("FO")
    expect(mcp).not.toHaveProperty("Side")
  })

  it.each([
    ["FO", []],
    ["", []],
    ["OBS", [{ index: 0, code: "SideInvalid" }]],
  ])("checks the side '%s' of a panel", (side, expected) => {
    const cdu = createEndpoint([], "CDU1", "Tcp", cduConnection, side)

    expect(getEndpointProblems([cdu], cduModels)).toEqual(expected)
  })
})

describe("getUsableConnectionType", () => {
  it("keeps the wanted type when the model has it and takes its own otherwise", () => {
    expect(getUsableConnectionType(cduModels, "MCP737PRO", "Tcp")).toBe("Tcp")
    expect(getUsableConnectionType(cduModels, "MCP737EL", "Tcp")).toBe("Serial")
    expect(getUsableConnectionType(cduModels, "CDU1", "Serial")).toBe("Tcp")
  })
})

describe("getFamilies", () => {
  it("lists each family once, in the order of its first model", () => {
    expect(getFamilies(otherModels).map((family) => family.Id)).toEqual([
      "MCP",
      "CDU",
      "",
    ])
  })

  it("carries the label of the family", () => {
    expect(getFamilies(models)).toEqual([
      { Id: "MCP", Label: "Mode control panel (MCP)" },
    ])
  })

  it("gives no family for no models", () => {
    expect(getFamilies([])).toEqual([])
  })
})

describe("getModelsOfFamily", () => {
  it("returns the models of a family in their listed order", () => {
    expect(
      getModelsOfFamily(otherModels, "MCP").map((option) => option.Model),
    ).toEqual(["MCP737EL", "MCP737NG", "MCP737PRO"])
  })

  it("returns the models without a family for an empty id", () => {
    expect(
      getModelsOfFamily(otherModels, "").map((option) => option.Model),
    ).toEqual(["HOMEMADE"])
  })

  it("returns nothing for an unknown family", () => {
    expect(getModelsOfFamily(otherModels, "OVHD")).toEqual([])
  })
})

describe("getSuggestedConnection", () => {
  it("fills empty fields with the defaults of the new model", () => {
    expect(
      getSuggestedConnection(
        models,
        "MCP737EL",
        "MCP737PRO",
        { host: "", tcpPort: "" },
        4500,
      ),
    ).toEqual({ host: "192.168.1.40", tcpPort: "4500" })
  })

  it("replaces the suggestion of the previous model", () => {
    expect(
      getSuggestedConnection(
        otherModels,
        "MCP737PRO",
        "CDU1",
        { host: "192.168.1.40", tcpPort: "4500" },
        4500,
      ),
    ).toEqual({ host: "", tcpPort: "6000" })
  })

  it("keeps what the user typed", () => {
    expect(
      getSuggestedConnection(
        otherModels,
        "MCP737PRO",
        "CDU1",
        { host: "10.0.0.7", tcpPort: "4999" },
        4500,
      ),
    ).toEqual({ host: "10.0.0.7", tcpPort: "4999" })
  })

  it("uses the general port for a model that is not in the list", () => {
    expect(
      getSuggestedConnection(
        models,
        "MCP737PRO",
        "UNKNOWN",
        { host: "192.168.1.40", tcpPort: "4500" },
        4501,
      ),
    ).toEqual({ host: "", tcpPort: "4501" })
  })
})
