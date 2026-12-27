import { test, expect } from "./fixtures"
import { CommandUpdateCpFlightSettings } from "@/types/commands"
import { CpFlightEndpoint, CpFlightSettingsUpdate } from "@/types/cpflight"

/** What the backend sends when the dialog opens: no panel yet, two serial ports */
const emptySettings: CpFlightSettingsUpdate = {
  Endpoints: [],
  AutoDetect: false,
  // The EL and NG connect by USB only; the PRO can use USB or TCP/IP
  Models: [
    {
      Model: "MCP737EL",
      Label: "MCP737EL",
      Connections: ["Serial"],
      Family: "MCP",
      FamilyLabel: "Mode control panel (MCP)",
      DefaultHost: "",
      DefaultTcpPort: 4500,
    },
    {
      Model: "MCP737NG",
      Label: "MCP737NG",
      Connections: ["Serial"],
      Family: "MCP",
      FamilyLabel: "Mode control panel (MCP)",
      DefaultHost: "",
      DefaultTcpPort: 4500,
    },
    {
      Model: "MCP737PRO",
      Label: "MCP737PRO",
      Connections: ["Serial", "Tcp"],
      Family: "MCP",
      FamilyLabel: "Mode control panel (MCP)",
      DefaultHost: "192.168.1.40",
      DefaultTcpPort: 4500,
    },
    // A model that the family catalogue does not list: it sits in the "Other models" group
    {
      Model: "HOMEMADE",
      Label: "My own panel",
      Connections: ["Serial"],
      Family: "",
      FamilyLabel: "",
      DefaultHost: "",
      DefaultTcpPort: 4500,
    },
  ],
  DefaultTcpPort: 4500,
  DefaultConnectTimeoutSeconds: 5,
  Ports: [
    { PortName: "COM5", IsCandidate: true },
    { PortName: "COM1", IsCandidate: false },
  ],
  Problems: [],
}

/** A stored serial panel, with capture off */
const elPanel: CpFlightEndpoint = {
  Name: "1",
  Model: "MCP737EL",
  Type: "Serial",
  Port: "COM5",
  Host: "",
  TcpPort: 4500,
  ConnectTimeoutSeconds: 5,
  Enabled: true,
}

test.describe("CPFlight panels dialog", () => {
  test("CPFlight panels - Adds a serial panel and a TCP/IP panel and applies the list", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandUpdateCpFlightSettings")
    await mobiFlightPage.initWithConnectedControllers()

    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: emptySettings,
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")

    await test.step("Show the add form with the model and the ports", async () => {
      await expect(
        dialog.getByText("No CPFlight panels added yet."),
      ).toBeVisible()
      await expect(
        dialog.getByRole("button", { name: "Add panel" }),
      ).toBeVisible()
      await expect(dialog.getByRole("combobox", { name: "Model" })).toHaveValue(
        "MCP737EL",
      )
    })

    await test.step("Add a serial panel", async () => {
      await dialog
        .getByRole("combobox", { name: "Serial port" })
        .selectOption("COM5")
      await dialog.getByRole("button", { name: "Add panel" }).click()
      await expect(dialog.getByText("MCP737EL 1")).toBeVisible()
      await expect(dialog.getByText("Serial port COM5")).toBeVisible()
    })

    await test.step("Offer a used port no more", async () => {
      await expect(dialog.getByRole("option", { name: /COM5/ })).toHaveCount(0)
    })

    await test.step("Add a TCP/IP panel and warn that it cannot connect yet", async () => {
      // Only the PRO can use TCP/IP
      await dialog
        .getByRole("combobox", { name: "Model" })
        .selectOption("MCP737PRO")
      await dialog.getByRole("radio", { name: "TCP/IP" }).click()
      await expect(dialog.getByLabel("TCP port")).toHaveValue("4500")

      // The three boxes share one bottom edge, even when a label wraps
      const bottoms = await Promise.all(
        [
          "Host name or IP address",
          "TCP port",
          "Connect timeout (seconds)",
        ].map(async (name) => {
          const box = await dialog.getByLabel(name).boundingBox()
          return Math.round((box?.y ?? 0) + (box?.height ?? 0))
        }),
      )
      expect(new Set(bottoms).size).toBe(1)
      await expect(dialog.getByLabel("Connect timeout (seconds)")).toHaveValue(
        "5",
      )
      await dialog.getByLabel("Connect timeout (seconds)").fill("12")
      await dialog.getByLabel("Host name or IP address").fill("192.168.1.40")
      await dialog.getByRole("button", { name: "Add panel" }).click()
      await expect(dialog.getByText("MCP737PRO 1")).toBeVisible()
      await expect(dialog.getByText("TCP/IP 192.168.1.40:4500")).toBeVisible()
      await expect(dialog.getByText(/experimental/)).toBeVisible()
    })

    await test.step("Send the whole list when Apply is pressed", async () => {
      await dialog.getByRole("button", { name: "Apply changes" }).click()
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      expect(commands).toHaveLength(1)
      const payload = (commands[0] as CommandUpdateCpFlightSettings).payload
      expect(payload.Endpoints.map((e) => e.Name)).toEqual(["1", "1"])
      expect(payload.Endpoints[0]).toMatchObject({
        Model: "MCP737EL",
        Type: "Serial",
        Port: "COM5",
      })
      expect(payload.Endpoints[1]).toMatchObject({
        Model: "MCP737PRO",
        Type: "Tcp",
        Host: "192.168.1.40",
        TcpPort: 4500,
        ConnectTimeoutSeconds: 12,
      })
    })
  })

  test("CPFlight panels - Offers TCP/IP only for the models that support it", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: emptySettings,
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    const model = dialog.getByRole("combobox", { name: "Model" })
    const tcpChoice = dialog.getByRole("radio", { name: "TCP/IP" })

    await test.step("Disable TCP/IP and say why for the USB-only EL", async () => {
      await expect(model).toHaveValue("MCP737EL")
      await expect(tcpChoice).toBeDisabled()
      await expect(
        dialog.getByText("This model connects by USB only."),
      ).toBeVisible()
    })

    await test.step("Enable TCP/IP for the PRO", async () => {
      await model.selectOption("MCP737PRO")
      await expect(tcpChoice).toBeEnabled()
      await expect(
        dialog.getByText("This model connects by USB only."),
      ).toBeHidden()
    })

    await test.step("Go back to USB when the model changes to one without TCP/IP", async () => {
      await tcpChoice.click()
      await expect(dialog.getByLabel("Host name or IP address")).toBeVisible()
      await model.selectOption("MCP737NG")
      await expect(tcpChoice).toBeDisabled()
      await expect(
        dialog.getByRole("combobox", { name: "Serial port" }),
      ).toBeVisible()
    })
  })

  test("CPFlight panels - Flags a stored panel whose model cannot use its connection", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: {
        ...emptySettings,
        Endpoints: [
          {
            Name: "1",
            Model: "MCP737EL",
            Type: "Tcp",
            Port: "",
            Host: "192.168.1.40",
            TcpPort: 4500,
            ConnectTimeoutSeconds: 5,
            Enabled: true,
          },
        ],
      },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")

    const problem = dialog.getByText("This model cannot be connected this way")
    await expect(problem).toBeVisible()

    // Removing the panel clears the problem, so the list can be applied
    await dialog.getByRole("button", { name: "Remove MCP737EL 1" }).click()
    await expect(problem).toBeHidden()
    await expect(
      dialog.getByRole("button", { name: "Apply changes" }),
    ).toBeEnabled()
  })

  test("CPFlight panels - Closes after the backend accepts the change and stays open when it refuses", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: emptySettings,
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    await dialog
      .getByRole("combobox", { name: "Serial port" })
      .selectOption("COM5")
    await dialog.getByRole("button", { name: "Add panel" }).click()

    await test.step("Stay open and show the reasons when the backend refuses", async () => {
      await dialog.getByRole("button", { name: "Apply changes" }).click()
      await mobiFlightPage.publishMessage({
        key: "CpFlightSettingsUpdate",
        payload: {
          ...emptySettings,
          Problems: [{ Code: "PortInvalid", Name: "1", Detail: null }],
        },
      })
      await expect(
        dialog.getByText("1: The serial port must look like COM5."),
      ).toBeVisible()
    })

    await test.step("Close when the backend accepts the change", async () => {
      await dialog.getByRole("button", { name: "Apply changes" }).click()
      await mobiFlightPage.publishMessage({
        key: "CpFlightSettingsUpdate",
        payload: {
          ...emptySettings,
          Endpoints: [
            {
              Name: "1",
              Model: "MCP737EL",
              Type: "Serial",
              Port: "COM5",
              Host: "",
              TcpPort: 4500,
              ConnectTimeoutSeconds: 5,
              Enabled: true,
            },
          ],
        },
      })
      await expect(dialog).toBeHidden()
    })
  })

  test("CPFlight panels - Groups the models by family and suggests the connection defaults", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: emptySettings,
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    const family = dialog.getByRole("combobox", { name: "Device family" })
    const model = dialog.getByRole("combobox", { name: "Model" })

    await test.step("Start with the first family and only its models", async () => {
      await expect(family).toHaveValue("MCP")
      await expect(model.getByRole("option")).toHaveCount(3)
    })

    await test.step("Suggest the catalogue address and port for the PRO", async () => {
      await model.selectOption("MCP737PRO")
      await dialog.getByRole("radio", { name: "TCP/IP" }).click()
      await expect(dialog.getByLabel("Host name or IP address")).toHaveValue(
        "192.168.1.40",
      )
      await expect(dialog.getByLabel("TCP port")).toHaveValue("4500")
    })

    await test.step("Keep an address the user typed when the model changes", async () => {
      await dialog.getByLabel("Host name or IP address").fill("10.0.0.7")
      await model.selectOption("MCP737NG")
      await model.selectOption("MCP737PRO")
      await dialog.getByRole("radio", { name: "TCP/IP" }).click()
      await expect(dialog.getByLabel("Host name or IP address")).toHaveValue(
        "10.0.0.7",
      )
    })

    await test.step("Put the models the catalogue does not list into their own group", async () => {
      await family.selectOption("")
      await expect(
        family.getByRole("option", { name: "Other models" }),
      ).toHaveCount(1)
      await expect(model).toHaveValue("HOMEMADE")
      await expect(model.getByRole("option")).toHaveCount(1)
    })
  })

  test("CPFlight panels - Clears the stored panel values at once, without Apply", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandClearCpFlightValues")
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: emptySettings,
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")

    await expect(dialog.getByText("Stored values cleared.")).toBeHidden()
    await dialog.getByRole("button", { name: "Clear stored values" }).click()

    const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
    expect(commands).toHaveLength(1)
    expect(commands[0].key).toBe("CommandClearCpFlightValues")
    await expect(dialog.getByText("Stored values cleared.")).toBeVisible()
    await expect(
      dialog.getByRole("button", { name: "Apply changes" }),
    ).toBeDisabled()
  })

  test("CPFlight panels - Switches capture on per panel and sends it with Apply", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandUpdateCpFlightSettings")
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: { ...emptySettings, Endpoints: [elPanel] },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    const capture = dialog.getByRole("checkbox", {
      name: "Capture traffic of MCP737EL 1",
    })

    await test.step("Capture is off by default and the capture section is hidden", async () => {
      await expect(capture).not.toBeChecked()
      await expect(dialog.getByTestId("cpflight-capture-section")).toBeHidden()
    })

    await test.step("Switching it on makes Apply available and sends the flag", async () => {
      await capture.click()
      await dialog.getByRole("button", { name: "Apply changes" }).click()
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      expect(commands).toHaveLength(1)
      const payload = (commands[0] as CommandUpdateCpFlightSettings).payload
      expect(payload.Endpoints[0].CaptureTraffic).toBe(true)
    })
  })

  test("CPFlight panels - Adds a note to the capture of a recording panel", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandAddCpFlightCaptureMark")
    await mobiFlightPage.trackCommand("CommandOpenCpFlightCaptureFolder")
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: {
        ...emptySettings,
        Endpoints: [{ ...elPanel, CaptureTraffic: true }],
      },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    const note = dialog.getByRole("textbox", { name: "Note for MCP737EL 1" })
    const mark = dialog.getByRole("button", { name: "Add note for MCP737EL 1" })

    await test.step("Wait for the panel while no capture is reported", async () => {
      await expect(dialog.getByText(/Waiting for the panel/)).toBeVisible()
      await expect(note).toBeDisabled()
      await expect(mark).toBeDisabled()
    })

    await test.step("Show the recording indicator and enable the note box", async () => {
      await mobiFlightPage.publishMessage({
        key: "CpFlightCaptureUpdate",
        payload: {
          Captures: [
            {
              Model: "MCP737EL",
              Name: "1",
              IsActive: true,
              FileName: "cpflight-capture_MCP737EL_20261227_120000.log",
            },
          ],
        },
      })
      await expect(
        dialog.getByText(
          "Recording to cpflight-capture_MCP737EL_20261227_120000.log",
        ),
      ).toBeVisible()
      await expect(note).toBeEnabled()
      await expect(mark).toBeDisabled()
    })

    await test.step("Send the note and clear the box", async () => {
      await note.fill("turned the NAV1 standby knob right three clicks")
      await mark.click()
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      expect(commands).toHaveLength(1)
      expect(commands[0]).toMatchObject({
        key: "CommandAddCpFlightCaptureMark",
        payload: {
          Model: "MCP737EL",
          Name: "1",
          Text: "turned the NAV1 standby knob right three clicks",
        },
      })
      await expect(note).toHaveValue("")
      await expect(dialog.getByText("Note added.")).toBeVisible()
    })

    await test.step("Tell when the capture stopped", async () => {
      await mobiFlightPage.publishMessage({
        key: "CpFlightCaptureUpdate",
        payload: {
          Captures: [
            {
              Model: "MCP737EL",
              Name: "1",
              IsActive: false,
              FileName: "cpflight-capture_MCP737EL_20261227_120000.log",
            },
          ],
        },
      })
      await expect(dialog.getByText(/Recording stopped/)).toBeVisible()
      await expect(note).toBeDisabled()
    })

    await test.step("Open the capture folder", async () => {
      await dialog.getByRole("button", { name: "Open capture folder" }).click()
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      expect(commands.map((c) => c.key)).toContain(
        "CommandOpenCpFlightCaptureFolder",
      )
    })
  })
})
