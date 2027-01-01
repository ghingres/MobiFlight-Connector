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
  DefaultModel: "MCP737EL",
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

  test("CPFlight panels - Adds a CDU for the first officer and changes its side", async ({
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
      payload: {
        ...emptySettings,
        Models: [
          ...emptySettings.Models,
          {
            Model: "CDU737PRO",
            Label: "CPFlight CDU737PRO",
            Connections: ["Tcp"],
            Family: "CDU",
            FamilyLabel: "Control display unit (CDU)",
            DefaultHost: "",
            DefaultTcpPort: 6000,
            Sides: [
              { Id: "CAPT", Label: "Captain" },
              { Id: "FO", Label: "First officer" },
            ],
          },
        ],
      },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")

    await test.step("Offer TCP/IP only, with the port of the CDU", async () => {
      await dialog
        .getByRole("combobox", { name: "Device family" })
        .selectOption("CDU")
      await expect(dialog.getByRole("radio", { name: "TCP/IP" })).toBeChecked()
      await expect(dialog.getByRole("radio", { name: "USB" })).toBeDisabled()
      await expect(
        dialog.getByRole("textbox", { name: "TCP port" }),
      ).toHaveValue("6000")
    })

    await test.step("Add it for the first officer", async () => {
      await dialog.getByRole("combobox", { name: /^Side/ }).selectOption("FO")
      await dialog.getByRole("textbox", { name: "Host" }).fill("192.168.1.50")
      await dialog.getByRole("button", { name: "Add panel" }).click()
      await expect(
        dialog.getByRole("combobox", { name: "Side of CDU737PRO 1" }),
      ).toHaveValue("FO")
    })

    await test.step("Change the side and apply", async () => {
      await dialog
        .getByRole("combobox", { name: "Side of CDU737PRO 1" })
        .selectOption("CAPT")
      await dialog.getByRole("button", { name: "Apply changes" }).click()

      const commands = await mobiFlightPage.getTrackedCommands()
      const update = commands?.pop() as CommandUpdateCpFlightSettings
      expect(update.payload.Endpoints).toHaveLength(1)
      expect(update.payload.Endpoints[0]).toMatchObject({
        Model: "CDU737PRO",
        Type: "Tcp",
        TcpPort: 6000,
        Side: "CAPT",
      })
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

  test("CPFlight panels - Starts the form with the default model of the configuration", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: { ...emptySettings, DefaultModel: "MCP737PRO" },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")

    await expect(dialog.getByRole("combobox", { name: "Model" })).toHaveValue(
      "MCP737PRO",
    )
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

    await test.step("The capture folder can be opened while capture is off", async () => {
      await mobiFlightPage.trackCommand("CommandOpenCpFlightCaptureFolder")
      await expect(
        dialog.getByText(/Finished recordings are kept here/),
      ).toBeVisible()
      await dialog.getByRole("button", { name: "Open capture folder" }).click()
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      expect(commands.map((c) => c.key)).toEqual([
        "CommandOpenCpFlightCaptureFolder",
      ])
    })

    await test.step("Switching it on makes Apply available and sends the flag", async () => {
      await capture.click()
      await dialog.getByRole("button", { name: "Apply changes" }).click()
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      expect(commands).toHaveLength(2)
      const payload = (commands[1] as CommandUpdateCpFlightSettings).payload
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
      await expect(
        dialog.getByText(/Finished recordings are kept here/),
      ).toBeHidden()
      await dialog.getByRole("button", { name: "Open capture folder" }).click()
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      expect(commands.map((c) => c.key)).toContain(
        "CommandOpenCpFlightCaptureFolder",
      )
    })
  })

  test("CPFlight panels - Reset panel sends the reset command for that panel", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandResetCpFlightPanel")
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: { ...emptySettings, Endpoints: [elPanel] },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")

    await dialog.getByRole("button", { name: "Reset panel MCP737EL 1" }).click()

    await expect(dialog.getByText(/Reset sent/)).toBeVisible()
    const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
    const resets = commands.filter((c) => c.key === "CommandResetCpFlightPanel")
    expect(resets).toHaveLength(1)
    expect(resets[0]).toMatchObject({
      payload: { Model: "MCP737EL", Name: "1" },
    })
  })

  test("CPFlight panels - Output test lights one LED at a time, notes each answer and ends the test", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandSetCpFlightTestOutput")
    await mobiFlightPage.trackCommand("CommandEndCpFlightOutputTest")
    await mobiFlightPage.trackCommand("CommandAddCpFlightCaptureMark")
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: {
        ...emptySettings,
        Endpoints: [{ ...elPanel, CaptureTraffic: true }],
      },
    })
    await mobiFlightPage.publishMessage({
      key: "CpFlightChecklistUpdate",
      payload: {
        Model: "MCP737EL",
        Steps: [],
        OutputSteps: [
          { Kind: "Led", Label: "N1" },
          { Kind: "Led", Label: "SPEED" },
        ],
      },
    })
    await mobiFlightPage.publishMessage({
      key: "CpFlightCaptureUpdate",
      payload: {
        Captures: [
          {
            Model: "MCP737EL",
            Name: "1",
            IsActive: true,
            FileName: "cpflight-capture_MCP737EL-1_20261227_120000.log",
          },
        ],
      },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    const outputTest = dialog.getByTestId("cpflight-capture-output-test")
    const setCommands = async () =>
      ((await mobiFlightPage.getTrackedCommands()) ?? [])
        .filter((c) => c.key === "CommandSetCpFlightTestOutput")
        .map(
          (c) => (c as { payload: { OutputId: string; On: boolean } }).payload,
        )

    await test.step("Nothing is switched until the owner starts the test", async () => {
      await expect(
        outputTest.getByText(/switches the panel's LEDs/),
      ).toBeVisible()
      expect(await setCommands()).toHaveLength(0)
    })

    await test.step("Start switches the first LED on", async () => {
      await outputTest
        .getByRole("button", { name: "Start output test for MCP737EL 1" })
        .click()
      await expect(outputTest.getByText("LED 1 of 2")).toBeVisible()
      await expect(outputTest.getByText(/N1 is switched on now/)).toBeVisible()
      expect(await setCommands()).toMatchObject([{ OutputId: "N1", On: true }])
    })

    await test.step("An answer writes a note, switches that LED off and the next one on", async () => {
      await outputTest
        .getByRole("button", { name: "MCP737EL 1: LED is lit" })
        .click()
      await expect(outputTest.getByText("LED 2 of 2")).toBeVisible()
      expect(await setCommands()).toMatchObject([
        { OutputId: "N1", On: true },
        { OutputId: "N1", On: false },
        { OutputId: "SPEED", On: true },
      ])
    })

    await test.step("The last answer ends the test", async () => {
      await outputTest
        .getByRole("button", { name: "MCP737EL 1: LED is not lit" })
        .click()
      await expect(outputTest.getByText(/Output test finished/)).toBeVisible()
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      expect(commands.map((c) => c.key)).toContain(
        "CommandEndCpFlightOutputTest",
      )
      const notes = commands
        .filter((c) => c.key === "CommandAddCpFlightCaptureMark")
        .map((c) => (c as { payload: { Text: string } }).payload.Text)
      expect(notes).toEqual([
        "STEP out 1/2 N1: lit",
        "STEP out 2/2 SPEED: not lit",
      ])
    })

    await test.step("A refusal stops the test and says why", async () => {
      await outputTest
        .getByRole("button", { name: "Start output test for MCP737EL 1" })
        .click()
      await mobiFlightPage.publishMessage({
        key: "CpFlightOutputTestResult",
        payload: {
          Model: "MCP737EL",
          Name: "1",
          OutputId: "N1",
          Result: "ConfigRunning",
        },
      })
      await expect(
        outputTest.getByText(/not possible while a config/),
      ).toBeVisible()
      await expect(outputTest.getByText("LED 1 of 2")).toBeHidden()
    })
  })

  test("CPFlight panels - Output test shows a value in a window and asks about it", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandSetCpFlightTestOutput")
    await mobiFlightPage.trackCommand("CommandEndCpFlightOutputTest")
    await mobiFlightPage.trackCommand("CommandAddCpFlightCaptureMark")
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: {
        ...emptySettings,
        Endpoints: [{ ...elPanel, CaptureTraffic: true }],
      },
    })
    await mobiFlightPage.publishMessage({
      key: "CpFlightChecklistUpdate",
      payload: {
        Model: "MCP737EL",
        Steps: [],
        OutputSteps: [{ Kind: "Led", Label: "N1" }],
        DisplaySteps: [
          {
            DisplayId: "LCD HEADING",
            Label: "HEADING",
            Value: "188",
            Prerequisites: [],
          },
          {
            DisplayId: "LCD HEADING",
            Label: "HEADING",
            Value: "359",
            Prerequisites: ["SPEED WINDOW"],
          },
        ],
      },
    })
    await mobiFlightPage.publishMessage({
      key: "CpFlightCaptureUpdate",
      payload: {
        Captures: [
          {
            Model: "MCP737EL",
            Name: "1",
            IsActive: true,
            FileName: "cpflight-capture_MCP737EL-1_20261227_120000.log",
          },
        ],
      },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    const outputTest = dialog.getByTestId("cpflight-capture-output-test")
    const setCommands = async () =>
      ((await mobiFlightPage.getTrackedCommands()) ?? [])
        .filter((c) => c.key === "CommandSetCpFlightTestOutput")
        .map(
          (c) =>
            (
              c as {
                payload: { OutputId: string; On: boolean; Value?: string }
              }
            ).payload,
        )

    await test.step("The LED comes first, then the window values", async () => {
      await outputTest
        .getByRole("button", { name: "Start output test for MCP737EL 1" })
        .click()
      await expect(outputTest.getByText("LED 1 of 3")).toBeVisible()
      await outputTest
        .getByRole("button", { name: "MCP737EL 1: LED is lit" })
        .click()
      await expect(outputTest.getByText("LED 2 of 3")).toBeVisible()
      await expect(
        outputTest.getByText(/HEADING window should show 188/),
      ).toBeVisible()
    })

    await test.step("A window value is sent with its display id and value", async () => {
      const sent = await setCommands()
      expect(sent.at(-1)).toMatchObject({
        OutputId: "LCD HEADING",
        On: true,
        Value: "188",
      })
    })

    await test.step("A window is answered with Yes or No, not Lit", async () => {
      await expect(
        outputTest.getByRole("button", { name: "MCP737EL 1: LED is lit" }),
      ).toBeHidden()
      await outputTest
        .getByRole("button", { name: "MCP737EL 1: window shows it" })
        .click()
      await expect(
        outputTest.getByText(/HEADING window should show 359/),
      ).toBeVisible()
      await expect(
        outputTest.getByText(/SPEED WINDOW is switched on first/),
      ).toBeVisible()
    })

    await test.step("No asks what the window showed and writes it in the note", async () => {
      await outputTest
        .getByRole("button", { name: "MCP737EL 1: window does not show it" })
        .click()
      await outputTest
        .getByRole("textbox", { name: /What did the window show/ })
        .fill("showed 358")
      await outputTest
        .getByRole("button", { name: "MCP737EL 1: save the note and continue" })
        .click()
      await expect(outputTest.getByText(/Output test finished/)).toBeVisible()

      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      const notes = commands
        .filter((c) => c.key === "CommandAddCpFlightCaptureMark")
        .map((c) => (c as { payload: { Text: string } }).payload.Text)
      expect(notes).toEqual([
        "STEP out 1/3 N1: lit",
        "STEP out 2/3 HEADING 188: yes",
        "STEP out 3/3 HEADING 359: no - showed 358",
      ])
      // No command turns a window "off": the windows keep their last test value
      const windowCommands = (await setCommands()).filter(
        (c) => c.Value !== undefined,
      )
      expect(windowCommands.every((c) => c.On)).toBe(true)
      expect(commands.map((c) => c.key)).toContain(
        "CommandEndCpFlightOutputTest",
      )
    })
  })

  test("CPFlight panels - Window switches turn a window output on or off for an input test", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandSetCpFlightTestOutput")
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: {
        ...emptySettings,
        Endpoints: [{ ...elPanel, CaptureTraffic: true }],
      },
    })
    await mobiFlightPage.publishMessage({
      key: "CpFlightChecklistUpdate",
      payload: {
        Model: "MCP737EL",
        Steps: [],
        OutputSteps: [{ Kind: "Led", Label: "N1" }],
        DisplaySteps: [],
        WindowOutputs: ["V/S WINDOW", "V/S"],
      },
    })
    await mobiFlightPage.publishMessage({
      key: "CpFlightCaptureUpdate",
      payload: {
        Captures: [
          {
            Model: "MCP737EL",
            Name: "1",
            IsActive: true,
            FileName: "cpflight-capture_MCP737EL-1_20261227_120000.log",
          },
        ],
      },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    const windows = dialog.getByTestId("cpflight-capture-windows")
    const setCommands = async () =>
      ((await mobiFlightPage.getTrackedCommands()) ?? [])
        .filter((c) => c.key === "CommandSetCpFlightTestOutput")
        .map(
          (c) =>
            (
              c as {
                payload: {
                  OutputId: string
                  On: boolean
                  Value?: string
                  LeaveAsIs?: boolean
                }
              }
            ).payload,
        )

    await test.step("Every output the device file names is offered once", async () => {
      await expect(windows).toBeVisible()
      await expect(
        windows.getByRole("button", { name: "V/S WINDOW on for MCP737EL 1" }),
      ).toHaveCount(1)
      await expect(
        windows.getByRole("button", { name: "V/S on for MCP737EL 1" }),
      ).toHaveCount(1)
    })

    await test.step("On and Off send the output without a value and leave it as it is", async () => {
      await windows
        .getByRole("button", { name: "V/S WINDOW on for MCP737EL 1" })
        .click()
      await windows
        .getByRole("button", { name: "V/S off for MCP737EL 1" })
        .click()
      await expect.poll(async () => (await setCommands()).length).toBe(2)
      const commands = await setCommands()
      expect(commands[0]).toMatchObject({
        OutputId: "V/S WINDOW",
        On: true,
        LeaveAsIs: true,
      })
      expect(commands[1]).toMatchObject({
        OutputId: "V/S",
        On: false,
        LeaveAsIs: true,
      })
      expect(commands.every((c) => c.Value === undefined)).toBe(true)
    })

    await test.step("A refusal is shown next to the switches", async () => {
      await mobiFlightPage.publishMessage({
        key: "CpFlightOutputTestResult",
        payload: {
          Model: "MCP737EL",
          Name: "1",
          OutputId: "V/S WINDOW",
          Result: "ConfigRunning",
        },
      })
      await expect(windows.getByRole("alert")).toContainText(
        "not possible while a config",
      )
    })
  })

  test("CPFlight panels - A knob step switches its window on by itself and clears it afterwards", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandPrepareCpFlightWindow")
    await mobiFlightPage.trackCommand("CommandAddCpFlightCaptureMark")
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: {
        ...emptySettings,
        Endpoints: [{ ...elPanel, CaptureTraffic: true }],
      },
    })
    await mobiFlightPage.publishMessage({
      key: "CpFlightChecklistUpdate",
      payload: {
        Model: "MCP737EL",
        Steps: [
          { Kind: "Button", Label: "HDG SEL" },
          {
            Kind: "Knob",
            Label: "VERTICAL SPEED",
            DisplayId: "LCD VERTICAL SPEED",
            BeforeTest: ["V/S WINDOW", "V/S"],
            StartValue: "1800",
          },
          { Kind: "Knob", Label: "HEADING", DisplayId: "LCD HEADING" },
        ],
        OutputSteps: [],
        DisplaySteps: [],
        WindowOutputs: ["V/S WINDOW", "V/S"],
      },
    })
    await mobiFlightPage.publishMessage({
      key: "CpFlightCaptureUpdate",
      payload: {
        Captures: [
          {
            Model: "MCP737EL",
            Name: "1",
            IsActive: true,
            FileName: "cpflight-capture_MCP737EL-1_20261227_120000.log",
          },
        ],
      },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    const checklist = dialog.getByTestId("cpflight-capture-checklist")
    const prepareCommands = async () =>
      ((await mobiFlightPage.getTrackedCommands()) ?? [])
        .filter((c) => c.key === "CommandPrepareCpFlightWindow")
        .map(
          (c) =>
            (c as { payload: { DisplayId: string; Prepare: boolean } }).payload,
        )
    const done = checklist.getByRole("button", {
      name: "Step done for MCP737EL 1",
    })

    await test.step("A button step prepares nothing", async () => {
      await done.click()
      await expect(checklist.getByText("Step 2 of 3")).toBeVisible()
    })

    await test.step("The V/S knob step is prepared when it comes up, and says so", async () => {
      await expect.poll(async () => (await prepareCommands()).length).toBe(1)
      expect((await prepareCommands())[0]).toEqual({
        DisplayId: "LCD VERTICAL SPEED",
        Prepare: true,
        Model: "MCP737EL",
        Name: "1",
      })
      await expect(
        checklist.getByTestId("cpflight-capture-prepared"),
      ).toContainText("V/S WINDOW, V/S")
      await expect(
        checklist.getByTestId("cpflight-capture-prepared"),
      ).toContainText("1800")
    })

    await test.step("Done clears the window; a window without preparation sends nothing", async () => {
      await done.click()
      await expect(checklist.getByText("Step 3 of 3")).toBeVisible()
      await expect.poll(async () => (await prepareCommands()).length).toBe(2)
      expect((await prepareCommands())[1]).toMatchObject({
        DisplayId: "LCD VERTICAL SPEED",
        Prepare: false,
      })
      await expect(
        checklist.getByTestId("cpflight-capture-prepared"),
      ).toHaveCount(0)
    })

    await test.step("Previous prepares the V/S window again", async () => {
      await checklist
        .getByRole("button", { name: "Previous step for MCP737EL 1" })
        .click()
      await expect.poll(async () => (await prepareCommands()).length).toBe(3)
      expect((await prepareCommands())[2]).toMatchObject({
        DisplayId: "LCD VERTICAL SPEED",
        Prepare: true,
      })
    })
  })

  test("CPFlight panels - Walks through the guided checklist and writes a note per step", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandRequestCpFlightChecklist")
    await mobiFlightPage.trackCommand("CommandAddCpFlightCaptureMark")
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
    const checklist = dialog.getByTestId("cpflight-capture-checklist")
    const done = dialog.getByRole("button", {
      name: "Step done for MCP737EL 1",
    })
    const skip = dialog.getByRole("button", {
      name: "Skip step for MCP737EL 1",
    })

    await test.step("Ask once for the checklist of the capturing model", async () => {
      await expect(checklist).toBeHidden()
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      const requests = commands.filter(
        (c) => c.key === "CommandRequestCpFlightChecklist",
      )
      expect(requests).toHaveLength(1)
      expect(requests[0]).toMatchObject({ payload: { Model: "MCP737EL" } })
    })

    await test.step("Show the first step once the checklist and the recording arrive", async () => {
      await mobiFlightPage.publishMessage({
        key: "CpFlightChecklistUpdate",
        payload: {
          Model: "MCP737EL",
          Steps: [
            { Kind: "Button", Label: "N1" },
            { Kind: "Switch", Label: "FD F/O" },
            { Kind: "Knob", Label: "HEADING" },
          ],
        },
      })
      await mobiFlightPage.publishMessage({
        key: "CpFlightCaptureUpdate",
        payload: {
          Captures: [
            {
              Model: "MCP737EL",
              Name: "1",
              IsActive: true,
              FileName: "cpflight-capture_MCP737EL-1_20261227_120000.log",
            },
          ],
        },
      })
      await expect(checklist.getByText("Step 1 of 3")).toBeVisible()
      await expect(
        checklist.getByText("Press and release N1, then wait one second."),
      ).toBeVisible()
      await expect(
        dialog.getByRole("button", { name: "Previous step for MCP737EL 1" }),
      ).toBeDisabled()
    })

    await test.step("Done writes a note and moves to the next step", async () => {
      await done.click()
      await expect(checklist.getByText("Step 2 of 3")).toBeVisible()
      await expect(
        checklist.getByText(/Flip FD F\/O to its other position/),
      ).toBeVisible()
    })

    await test.step("Skip writes a note and moves on, and Previous goes back", async () => {
      await skip.click()
      await expect(checklist.getByText("Step 3 of 3")).toBeVisible()
      await expect(
        checklist.getByText(/Turn the knob of the HEADING window/),
      ).toBeVisible()
      await dialog
        .getByRole("button", { name: "Previous step for MCP737EL 1" })
        .click()
      await expect(checklist.getByText("Step 2 of 3")).toBeVisible()
    })

    await test.step("Finish the list", async () => {
      await skip.click()
      await done.click()
      await expect(checklist.getByText(/All steps are done/)).toBeVisible()
      await expect(done).toBeDisabled()
    })

    await test.step("The notes name the step, the control and the outcome", async () => {
      const commands = (await mobiFlightPage.getTrackedCommands()) ?? []
      const texts = commands
        .filter((c) => c.key === "CommandAddCpFlightCaptureMark")
        .map((c) => (c as { payload: { Text: string } }).payload.Text)
      expect(texts).toEqual([
        "STEP 1/3 Button N1: done",
        "STEP 2/3 Switch FD F/O: skipped",
        // Previous went back to step 2, which was skipped again
        "STEP 2/3 Switch FD F/O: skipped",
        "STEP 3/3 Knob HEADING: done",
      ])
    })
  })

  test("CPFlight panels - Gives every connected module a guided checklist and an output test", async ({
    controllerManagementPage,
    page,
  }) => {
    const { mobiFlightPage } = controllerManagementPage
    await controllerManagementPage.gotoPage()
    await mobiFlightPage.trackCommand("CommandRequestCpFlightChecklist")
    await mobiFlightPage.trackCommand("CommandAddCpFlightCaptureMark")
    await mobiFlightPage.trackCommand("CommandSetCpFlightTestOutput")
    await mobiFlightPage.trackCommand("CommandEndCpFlightOutputTest")
    await mobiFlightPage.initWithConnectedControllers()
    await page.getByRole("button", { name: "CPFlight panels" }).click()
    await mobiFlightPage.publishMessage({
      key: "CpFlightSettingsUpdate",
      payload: {
        ...emptySettings,
        Endpoints: [{ ...elPanel, CaptureTraffic: true }],
      },
    })
    await mobiFlightPage.publishMessage({
      key: "CpFlightCaptureUpdate",
      payload: {
        Captures: [
          {
            Model: "MCP737EL",
            Name: "1",
            IsActive: true,
            FileName: "cpflight-capture_test.log",
            Modules: [
              { Id: "ATC1", Name: "CPFlight ATC737" },
              { Id: "EFI1", Name: "CPFlight EFIS737 CAPT" },
            ],
          },
        ],
      },
    })
    const dialog = page.getByTestId("cpflight-settings-dialog")
    const targets = dialog.getByTestId("cpflight-capture-targets")
    const checklist = dialog.getByTestId("cpflight-capture-checklist")
    const payloadsOf = async (key: string) =>
      ((await mobiFlightPage.getTrackedCommands()) ?? [])
        .filter((c) => c.key === key)
        .map((c) => (c as { payload: Record<string, unknown> }).payload)

    await test.step("Ask for the checklist of the panel and of each module", async () => {
      await expect(targets.getByRole("button")).toHaveCount(3)
      expect(await payloadsOf("CommandRequestCpFlightChecklist")).toEqual([
        { Model: "MCP737EL" },
        { Model: "MCP737EL", ModuleId: "ATC1" },
        { Model: "MCP737EL", ModuleId: "EFI1" },
      ])
    })

    await test.step("Finish the panel itself and go on with the next one", async () => {
      await mobiFlightPage.publishMessage({
        key: "CpFlightChecklistUpdate",
        payload: {
          Model: "MCP737EL",
          ModuleId: "",
          Steps: [{ Kind: "Button", Label: "N1" }],
          OutputSteps: [],
        },
      })
      await mobiFlightPage.publishMessage({
        key: "CpFlightChecklistUpdate",
        payload: {
          Model: "MCP737EL",
          ModuleId: "ATC1",
          Steps: [
            { Kind: "HoldButton", Label: "TEST", Count: 2 },
            { Kind: "Value", Label: "TRANSPONDER CODE", Value: "1234" },
          ],
          OutputSteps: [{ Kind: "Led", Label: "XPNDR FAIL" }],
        },
      })
      await mobiFlightPage.publishMessage({
        key: "CpFlightChecklistUpdate",
        payload: {
          Model: "MCP737EL",
          ModuleId: "EFI1",
          Steps: [
            {
              Kind: "Selector",
              Label: "ND MODE CAPT",
              Positions: ["APP", "VOR", "MAP"],
            },
            { Kind: "StepKnob", Label: "BARO CAPT", Count: 3 },
          ],
          OutputSteps: [],
        },
      })
      await dialog
        .getByRole("button", { name: "Step done for MCP737EL 1" })
        .click()
      await targets
        .getByRole("button", { name: "Next panel: CPFlight ATC737" })
        .click()
      await expect(
        checklist.getByText(/Press TEST and hold it for 2 seconds/),
      ).toBeVisible()
    })

    await test.step("The notes and the output test name the module", async () => {
      await dialog
        .getByRole("button", { name: "Skip step for CPFlight ATC737" })
        .click()
      await expect(
        checklist.getByText(/Set TRANSPONDER CODE to 1234/),
      ).toBeVisible()
      await dialog
        .getByRole("button", { name: "Step done for CPFlight ATC737" })
        .click()
      await dialog
        .getByRole("button", { name: "Start output test for CPFlight ATC737" })
        .click()
      await dialog
        .getByRole("button", { name: "CPFlight ATC737: LED is lit" })
        .click()
      await expect(
        targets.getByRole("button", {
          name: /ATC737.*Finished, 1 skipped.*output test done/,
        }),
      ).toBeVisible()
    })

    await test.step("Finish the last module", async () => {
      await targets.getByRole("button", { name: /EFIS737 CAPT.*Not/ }).click()
      await expect(
        checklist.getByText(/one at a time.*APP, VOR, MAP/),
      ).toBeVisible()
      const done = dialog.getByRole("button", {
        name: "Step done for CPFlight EFIS737 CAPT",
      })
      await done.click()
      await expect(
        checklist.getByText(/Turn BARO CAPT 3 slow clicks/),
      ).toBeVisible()
      await done.click()
      await expect(targets.getByText(/Every panel is done/)).toBeVisible()
      await expect(dialog.getByTestId("cpflight-capture-file")).toContainText(
        "cpflight-capture_test.log",
      )
    })

    await test.step("The commands were sent for the right panel or module", async () => {
      const notes = await payloadsOf("CommandAddCpFlightCaptureMark")
      expect(notes.map((note) => note.Text)).toEqual([
        "STEP 1/1 Button N1: done",
        "STEP ATC1 1/2 HoldButton TEST: skipped",
        "STEP ATC1 2/2 Value TRANSPONDER CODE 1234: done",
        "STEP out ATC1 1/1 XPNDR FAIL: lit",
        "STEP EFI1 1/2 Selector ND MODE CAPT: done",
        "STEP EFI1 2/2 StepKnob BARO CAPT: done",
      ])
      const switched = await payloadsOf("CommandSetCpFlightTestOutput")
      expect(switched).toHaveLength(2)
      expect(switched[0]).toMatchObject({
        ModuleId: "ATC1",
        OutputId: "XPNDR FAIL",
        On: true,
      })
      expect(await payloadsOf("CommandEndCpFlightOutputTest")).toContainEqual({
        Model: "MCP737EL",
        Name: "1",
        ModuleId: "ATC1",
      })
    })
  })
})
