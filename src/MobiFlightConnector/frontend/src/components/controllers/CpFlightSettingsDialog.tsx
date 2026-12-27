import ConfirmationDialog from "@/components/ConfirmationDialog"
import { Alert } from "@/components/ui/alert"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Input } from "@/components/ui/input"
import { Label } from "@/components/ui/label"
import { RadioGroup, RadioGroupItem } from "@/components/ui/radio-group"
import { Switch } from "@/components/ui/switch"
import {
  createEndpoint,
  getEndpointProblems,
  getFamilies,
  getModelsOfFamily,
  getSuggestedConnection,
  isSameSettings,
  supportsConnection,
} from "@/lib/cpflight"
import { useAppMessage } from "@/lib/hooks/appMessage"
import messageExchange from "@/lib/messageExchange"
import {
  CpFlightCaptureStatus,
  CpFlightCaptureUpdate,
  CpFlightConnectionType,
  CpFlightEndpoint,
  CpFlightSettingsUpdate,
} from "@/types/cpflight"
import { IconTrash } from "@tabler/icons-react"
import { useEffect, useState } from "react"
import { useTranslation } from "react-i18next"

/** What the user edits in the dialog; Apply sends it to the backend as a whole */
type CpFlightDraft = {
  Endpoints: CpFlightEndpoint[]
  AutoDetect: boolean
}

/** How often (ms) the open dialog asks which panels are capturing, so the indicator follows a late connect */
const captureRefreshMs = 3000

/** The key of one panel in the note boxes and the capture list */
const panelKey = (panel: { Model: string; Name: string }) =>
  `${panel.Model}-${panel.Name}`

// Same look as the text inputs, for the drop-downs the UI kit has no component for
const selectClassName =
  "border-input bg-background h-9 w-full rounded-md border px-3 text-sm shadow-xs"

/**
 * The button and dialog that manage the CPFlight panels (serial ports and TCP/IP addresses).
 * The user edits a draft and Apply sends the whole list to the backend, which checks it, stores it and
 * restarts the controllers (issue #1694: configuration happens in React on a draft).
 */
const CpFlightSettingsDialog = () => {
  const { t } = useTranslation("controller-management")

  const [isOpen, setIsOpen] = useState(false)
  const [isApplying, setIsApplying] = useState(false)
  const [isDiscardConfirmationOpen, setIsDiscardConfirmationOpen] =
    useState(false)

  // What the backend last told us, and the copy the user edits
  const [stored, setStored] = useState<CpFlightSettingsUpdate | null>(null)
  const [draft, setDraft] = useState<CpFlightDraft | null>(null)

  // True once the user cleared the stored panel values with the dialog open; the clear takes effect at once
  const [areValuesCleared, setAreValuesCleared] = useState(false)

  // Which panels capture right now (from the backend), and the note typed for each panel
  const [captures, setCaptures] = useState<CpFlightCaptureStatus[]>([])
  const [notes, setNotes] = useState<Record<string, string>>({})
  // The panel whose note was just added, for the confirmation next to its button
  const [lastMarkedPanel, setLastMarkedPanel] = useState<string | null>(null)

  // Inputs of the "add a panel" form
  const [newType, setNewType] = useState<CpFlightConnectionType>("Serial")
  const [newModel, setNewModel] = useState("")
  const [newPort, setNewPort] = useState("")
  const [newHost, setNewHost] = useState("")
  const [newTcpPort, setNewTcpPort] = useState("")
  const [newConnectTimeout, setNewConnectTimeout] = useState("")

  const storedDraft: CpFlightDraft | null = stored && {
    Endpoints: stored.Endpoints,
    AutoDetect: stored.AutoDetect,
  }
  const isDirty =
    draft !== null &&
    storedDraft !== null &&
    !isSameSettings(draft, storedDraft)

  useAppMessage("CpFlightSettingsUpdate", (message: { payload: unknown }) => {
    const update = message.payload as CpFlightSettingsUpdate
    setStored(update)

    // A refused update leaves the dialog open with the draft, so the user can fix it.
    if (isApplying) {
      setIsApplying(false)
      if (update.Problems.length === 0) {
        // Accepted: the backend's list is now the stored one, so the draft starts from it again
        setDraft({
          Endpoints: update.Endpoints,
          AutoDetect: update.AutoDetect,
        })
        setIsOpen(false)
      }
      return
    }

    // New information only replaces the draft while the user has not changed it
    setDraft((current) => {
      const hasUserChanges =
        current !== null &&
        stored !== null &&
        !isSameSettings(current, {
          Endpoints: stored.Endpoints,
          AutoDetect: stored.AutoDetect,
        })
      return hasUserChanges
        ? current
        : { Endpoints: update.Endpoints, AutoDetect: update.AutoDetect }
    })
    // The first model of the list starts the form; its catalogue defaults fill the TCP/IP fields
    const startModel =
      update.Models.find((option) => option.Model === newModel) ??
      update.Models[0]
    setNewModel((current) => current || startModel?.Model || "")
    setNewHost((current) => current || startModel?.DefaultHost || "")
    setNewTcpPort(
      (current) =>
        current || String(startModel?.DefaultTcpPort ?? update.DefaultTcpPort),
    )
    setNewConnectTimeout(
      (current) => current || String(update.DefaultConnectTimeoutSeconds),
    )
  })

  useAppMessage("CpFlightCaptureUpdate", (message: { payload: unknown }) => {
    const update = message.payload as CpFlightCaptureUpdate
    setCaptures(update.Captures ?? [])
  })

  // While the dialog is open, ask now and then which panels capture
  useEffect(() => {
    if (!isOpen) return
    const timer = window.setInterval(() => {
      messageExchange.publish({
        key: "CommandRequestCpFlightCaptures",
        payload: {},
      })
    }, captureRefreshMs)
    return () => window.clearInterval(timer)
  }, [isOpen])

  const openDialog = () => {
    setIsOpen(true)
    // The backend answers with the settings and a fresh list of serial ports
    messageExchange.publish({
      key: "CommandRequestCpFlightSettings",
      payload: {},
    })
  }

  const closeDialog = () => {
    setIsOpen(false)
    setAreValuesCleared(false)
    setIsDiscardConfirmationOpen(false)
    // The next time the dialog opens it starts from what is stored
    if (storedDraft) setDraft(storedDraft)
  }

  const requestClose = () => {
    if (isDirty) setIsDiscardConfirmationOpen(true)
    else closeDialog()
  }

  const clearValues = () => {
    messageExchange.publish({
      key: "CommandClearCpFlightValues",
      payload: {},
    })
    setAreValuesCleared(true)
  }

  const addMark = (endpoint: CpFlightEndpoint) => {
    const key = panelKey(endpoint)
    const text = (notes[key] ?? "").trim()
    if (text === "") return
    messageExchange.publish({
      key: "CommandAddCpFlightCaptureMark",
      payload: { Model: endpoint.Model, Name: endpoint.Name, Text: text },
    })
    setNotes({ ...notes, [key]: "" })
    setLastMarkedPanel(key)
  }

  const openCaptureFolder = () => {
    messageExchange.publish({
      key: "CommandOpenCpFlightCaptureFolder",
      payload: {},
    })
  }

  const applyChanges = () => {
    if (!draft) return
    setIsApplying(true)
    messageExchange.publish({
      key: "CommandUpdateCpFlightSettings",
      payload: { Endpoints: draft.Endpoints, AutoDetect: draft.AutoDetect },
    })
  }

  const models = stored?.Models ?? []
  const draftEndpoints = draft?.Endpoints ?? []
  const problems = getEndpointProblems(draftEndpoints, models)
  const usedPorts = new Set(
    draftEndpoints
      .filter((endpoint) => endpoint.Type === "Serial")
      .map((endpoint) => endpoint.Port.toUpperCase()),
  )
  const freePorts = (stored?.Ports ?? []).filter(
    (port) => !usedPorts.has(port.PortName.toUpperCase()),
  )
  const hasTcpEndpoint = draftEndpoints.some(
    (endpoint) => endpoint.Type === "Tcp",
  )
  // The EL and NG connect by USB only; the TCP/IP choice is offered for the models that support it
  const canUseTcp = supportsConnection(models, newModel, "Tcp")

  const families = getFamilies(models)
  const newFamily = models.find((option) => option.Model === newModel)?.Family
  const modelsOfFamily = getModelsOfFamily(models, newFamily ?? "")

  const selectFamily = (familyId: string) => {
    const firstModel = getModelsOfFamily(models, familyId)[0]
    if (firstModel) selectModel(firstModel.Model)
  }

  const selectModel = (model: string) => {
    // The TCP/IP fields follow the model's catalogue defaults unless the user typed their own
    const suggestion = getSuggestedConnection(
      models,
      newModel,
      model,
      { host: newHost, tcpPort: newTcpPort },
      stored?.DefaultTcpPort ?? 0,
    )
    setNewHost(suggestion.host)
    setNewTcpPort(suggestion.tcpPort)
    setNewModel(model)
    // A form set to TCP/IP goes back to USB when the new model cannot use TCP/IP
    if (newType === "Tcp" && !supportsConnection(models, model, "Tcp"))
      setNewType("Serial")
  }

  const parsedNewTcpPort = Number(newTcpPort)
  const parsedNewConnectTimeout = Number(newConnectTimeout)
  const canAdd =
    newModel !== "" &&
    (newType === "Serial"
      ? newPort !== ""
      : newHost.trim() !== "" &&
        Number.isInteger(parsedNewTcpPort) &&
        Number.isInteger(parsedNewConnectTimeout))

  const addPanel = () => {
    if (!draft || !canAdd) return
    const endpoint = createEndpoint(draft.Endpoints, newModel, newType, {
      port: newPort,
      host: newHost,
      tcpPort: parsedNewTcpPort,
      connectTimeoutSeconds: parsedNewConnectTimeout,
    })
    setDraft({ ...draft, Endpoints: [...draft.Endpoints, endpoint] })
    setNewPort("")
    setNewHost(
      models.find((option) => option.Model === newModel)?.DefaultHost ?? "",
    )
  }

  const updateEndpoint = (
    index: number,
    changes: Partial<CpFlightEndpoint>,
  ) => {
    if (!draft) return
    setDraft({
      ...draft,
      Endpoints: draft.Endpoints.map((endpoint, position) =>
        position === index ? { ...endpoint, ...changes } : endpoint,
      ),
    })
  }

  const removeEndpoint = (index: number) => {
    if (!draft) return
    setDraft({
      ...draft,
      Endpoints: draft.Endpoints.filter((_, position) => position !== index),
    })
  }

  const describeConnection = (endpoint: CpFlightEndpoint) =>
    endpoint.Type === "Serial"
      ? t("ControllerManagement.CpFlight.Row.Serial", { port: endpoint.Port })
      : t("ControllerManagement.CpFlight.Row.Tcp", {
          host: endpoint.Host,
          port: endpoint.TcpPort,
          seconds: endpoint.ConnectTimeoutSeconds,
        })

  return (
    <>
      <Button variant="outline" onClick={openDialog}>
        {t("ControllerManagement.CpFlight.Button")}
      </Button>

      <Dialog
        open={isOpen}
        onOpenChange={(open) => (open ? setIsOpen(true) : requestClose())}
      >
        <DialogContent
          className="flex max-h-[85vh] max-w-2xl flex-col"
          data-testid="cpflight-settings-dialog"
        >
          <DialogHeader>
            <DialogTitle>
              {t("ControllerManagement.CpFlight.Title")}
            </DialogTitle>
            <DialogDescription>
              {t("ControllerManagement.CpFlight.Description")}
            </DialogDescription>
          </DialogHeader>

          <div className="min-h-0 grow overflow-y-auto">
            <div className="flex flex-col gap-4 pr-3">
              {draftEndpoints.length === 0 ? (
                <p className="text-muted-foreground">
                  {t("ControllerManagement.CpFlight.List.Empty")}
                </p>
              ) : (
                <ul
                  className="flex flex-col gap-2"
                  aria-label={t("ControllerManagement.CpFlight.List.Label")}
                >
                  {draftEndpoints.map((endpoint, index) => {
                    const panelName = `${endpoint.Model} ${endpoint.Name}`
                    const panelProblems = problems.filter(
                      (problem) => problem.index === index,
                    )
                    return (
                      <li
                        key={`${endpoint.Model}-${endpoint.Name}`}
                        className="border-border flex flex-col gap-1 rounded-md border p-3"
                      >
                        <div className="flex flex-row items-center gap-3">
                          <div className="flex min-w-0 grow flex-col">
                            <span className="truncate font-semibold">
                              {panelName}
                            </span>
                            <span className="text-muted-foreground text-sm">
                              {describeConnection(endpoint)}
                            </span>
                          </div>
                          <Switch
                            checked={endpoint.Enabled}
                            aria-label={t(
                              "ControllerManagement.CpFlight.Row.Enable",
                              { name: panelName },
                            )}
                            onCheckedChange={(enabled) =>
                              updateEndpoint(index, { Enabled: enabled })
                            }
                          />
                          <Button
                            variant="ghost"
                            size="icon"
                            aria-label={t(
                              "ControllerManagement.CpFlight.Row.Remove",
                              { name: panelName },
                            )}
                            onClick={() => removeEndpoint(index)}
                          >
                            <IconTrash />
                          </Button>
                        </div>
                        <div className="flex flex-row items-center gap-2">
                          <Checkbox
                            id={`cpflight-capture-${panelKey(endpoint)}`}
                            checked={endpoint.CaptureTraffic === true}
                            aria-label={t(
                              "ControllerManagement.CpFlight.Capture.Enable",
                              { name: panelName },
                            )}
                            onCheckedChange={(checked) =>
                              updateEndpoint(index, {
                                CaptureTraffic: checked === true,
                              })
                            }
                          />
                          <Label
                            htmlFor={`cpflight-capture-${panelKey(endpoint)}`}
                            className="text-sm"
                          >
                            {t("ControllerManagement.CpFlight.Capture.Row")}
                          </Label>
                        </div>
                        {panelProblems.map((problem) => (
                          <p
                            key={problem.code}
                            role="alert"
                            className="text-destructive text-sm"
                          >
                            {t(
                              `ControllerManagement.CpFlight.Problems.${problem.code}`,
                            )}
                          </p>
                        ))}
                      </li>
                    )
                  })}
                </ul>
              )}

              {hasTcpEndpoint && (
                <Alert>
                  {t("ControllerManagement.CpFlight.TcpExperimental")}
                </Alert>
              )}

              <fieldset className="border-border flex flex-col gap-3 rounded-md border p-3">
                <legend className="px-1 font-semibold">
                  {t("ControllerManagement.CpFlight.Add.Title")}
                </legend>

                <Label className="flex flex-col gap-1">
                  {t("ControllerManagement.CpFlight.Add.Family")}
                  <select
                    className={selectClassName}
                    value={newFamily ?? ""}
                    onChange={(event) => selectFamily(event.target.value)}
                  >
                    {families.map((family) => (
                      <option key={family.Id} value={family.Id}>
                        {family.Id === ""
                          ? t("ControllerManagement.CpFlight.Add.OtherFamily")
                          : family.Label}
                      </option>
                    ))}
                  </select>
                </Label>

                <Label className="flex flex-col gap-1">
                  {t("ControllerManagement.CpFlight.Add.Model")}
                  <select
                    className={selectClassName}
                    value={newModel}
                    onChange={(event) => selectModel(event.target.value)}
                  >
                    {modelsOfFamily.map((option) => (
                      <option key={option.Model} value={option.Model}>
                        {option.Label}
                      </option>
                    ))}
                  </select>
                </Label>

                <div className="flex flex-col gap-1">
                  <Label id="cpflight-connection-label">
                    {t("ControllerManagement.CpFlight.Add.Connection")}
                  </Label>
                  <RadioGroup
                    aria-labelledby="cpflight-connection-label"
                    className="flex flex-row gap-6"
                    value={newType}
                    onValueChange={(value) =>
                      setNewType(value as CpFlightConnectionType)
                    }
                  >
                    <Label className="flex flex-row items-center gap-2">
                      <RadioGroupItem value="Serial" />
                      {t("ControllerManagement.CpFlight.Add.Serial")}
                    </Label>
                    <Label className="flex flex-row items-center gap-2">
                      <RadioGroupItem value="Tcp" disabled={!canUseTcp} />
                      {t("ControllerManagement.CpFlight.Add.Tcp")}
                    </Label>
                  </RadioGroup>
                  {!canUseTcp && (
                    <span className="text-muted-foreground text-sm">
                      {t("ControllerManagement.CpFlight.Add.UsbOnly")}
                    </span>
                  )}
                </div>

                {newType === "Serial" ? (
                  <Label className="flex flex-col gap-1">
                    {t("ControllerManagement.CpFlight.Add.Port")}
                    <select
                      className={selectClassName}
                      value={newPort}
                      onChange={(event) => setNewPort(event.target.value)}
                    >
                      <option value="">
                        {t("ControllerManagement.CpFlight.Add.PortPlaceholder")}
                      </option>
                      {freePorts.map((port) => (
                        <option key={port.PortName} value={port.PortName}>
                          {port.IsCandidate
                            ? t(
                                "ControllerManagement.CpFlight.Add.PortCandidate",
                                {
                                  port: port.PortName,
                                },
                              )
                            : port.PortName}
                        </option>
                      ))}
                    </select>
                    {freePorts.length === 0 && (
                      <span className="text-muted-foreground text-sm font-normal">
                        {t("ControllerManagement.CpFlight.Add.NoPorts")}
                      </span>
                    )}
                  </Label>
                ) : (
                  <div className="flex flex-row items-end gap-3">
                    <Label className="flex grow flex-col gap-1">
                      {t("ControllerManagement.CpFlight.Add.Host")}
                      <Input
                        value={newHost}
                        onChange={(event) => setNewHost(event.target.value)}
                      />
                    </Label>
                    <Label className="flex w-28 flex-col gap-1">
                      {t("ControllerManagement.CpFlight.Add.TcpPort")}
                      <Input
                        inputMode="numeric"
                        value={newTcpPort}
                        onChange={(event) => setNewTcpPort(event.target.value)}
                      />
                    </Label>
                    <Label className="flex w-48 flex-col gap-1">
                      {t("ControllerManagement.CpFlight.Add.ConnectTimeout")}
                      <Input
                        inputMode="numeric"
                        value={newConnectTimeout}
                        onChange={(event) =>
                          setNewConnectTimeout(event.target.value)
                        }
                      />
                    </Label>
                  </div>
                )}

                <div>
                  <Button
                    variant="secondary"
                    disabled={!canAdd}
                    onClick={addPanel}
                  >
                    {t("ControllerManagement.CpFlight.Add.Button")}
                  </Button>
                </div>
              </fieldset>

              <div className="flex flex-row items-start gap-2">
                <Checkbox
                  id="cpflight-auto-detect"
                  checked={draft?.AutoDetect ?? false}
                  onCheckedChange={(checked) =>
                    draft &&
                    setDraft({ ...draft, AutoDetect: checked === true })
                  }
                />
                <div className="flex flex-col">
                  <Label htmlFor="cpflight-auto-detect">
                    {t("ControllerManagement.CpFlight.AutoDetect.Label")}
                  </Label>
                  <span className="text-muted-foreground text-sm">
                    {t("ControllerManagement.CpFlight.AutoDetect.Hint")}
                  </span>
                </div>
              </div>

              <div className="flex flex-col gap-2">
                <Label>{t("ControllerManagement.CpFlight.Values.Title")}</Label>
                <span className="text-muted-foreground text-sm">
                  {t("ControllerManagement.CpFlight.Values.Hint")}
                </span>
                <div className="flex flex-row items-center gap-3">
                  <Button variant="outline" onClick={clearValues}>
                    {t("ControllerManagement.CpFlight.Values.Clear")}
                  </Button>
                  {areValuesCleared && (
                    <span role="status" className="text-sm">
                      {t("ControllerManagement.CpFlight.Values.Cleared")}
                    </span>
                  )}
                </div>
              </div>

              {stored && stored.Endpoints.some((e) => e.CaptureTraffic) && (
                <div
                  className="flex flex-col gap-2"
                  data-testid="cpflight-capture-section"
                >
                  <Label>
                    {t("ControllerManagement.CpFlight.Capture.Title")}
                  </Label>
                  <span className="text-muted-foreground text-sm">
                    {t("ControllerManagement.CpFlight.Capture.Hint")}
                  </span>
                  {stored.Endpoints.filter((e) => e.CaptureTraffic).map(
                    (endpoint) => {
                      const key = panelKey(endpoint)
                      const panelName = `${endpoint.Model} ${endpoint.Name}`
                      const status = captures.find(
                        (capture) => panelKey(capture) === key,
                      )
                      const canMark = status?.IsActive === true
                      return (
                        <div
                          key={key}
                          className="border-border flex flex-col gap-2 rounded-md border p-3"
                        >
                          <div className="flex flex-row items-center gap-2">
                            <span className="font-semibold">{panelName}</span>
                            <span
                              role="status"
                              className={
                                canMark
                                  ? "text-sm font-semibold text-red-600"
                                  : "text-muted-foreground text-sm"
                              }
                            >
                              {!endpoint.Enabled
                                ? t(
                                    "ControllerManagement.CpFlight.Capture.Disabled",
                                  )
                                : status === undefined
                                  ? t(
                                      "ControllerManagement.CpFlight.Capture.Waiting",
                                    )
                                  : status.IsActive
                                    ? t(
                                        "ControllerManagement.CpFlight.Capture.Recording",
                                        { file: status.FileName },
                                      )
                                    : t(
                                        "ControllerManagement.CpFlight.Capture.Stopped",
                                        { file: status.FileName },
                                      )}
                            </span>
                          </div>
                          <div className="flex flex-row items-center gap-2">
                            <Input
                              value={notes[key] ?? ""}
                              disabled={!canMark}
                              maxLength={300}
                              placeholder={t(
                                "ControllerManagement.CpFlight.Capture.NotePlaceholder",
                              )}
                              aria-label={t(
                                "ControllerManagement.CpFlight.Capture.Note",
                                { name: panelName },
                              )}
                              onChange={(e) =>
                                setNotes({ ...notes, [key]: e.target.value })
                              }
                              onKeyDown={(e) => {
                                if (e.key === "Enter") addMark(endpoint)
                              }}
                            />
                            <Button
                              variant="outline"
                              disabled={
                                !canMark || (notes[key] ?? "").trim() === ""
                              }
                              aria-label={t(
                                "ControllerManagement.CpFlight.Capture.Mark",
                                { name: panelName },
                              )}
                              onClick={() => addMark(endpoint)}
                            >
                              {t(
                                "ControllerManagement.CpFlight.Capture.MarkButton",
                              )}
                            </Button>
                          </div>
                          {lastMarkedPanel === key && (
                            <span role="status" className="text-sm">
                              {t(
                                "ControllerManagement.CpFlight.Capture.Marked",
                              )}
                            </span>
                          )}
                        </div>
                      )
                    },
                  )}
                  <div>
                    <Button variant="outline" onClick={openCaptureFolder}>
                      {t("ControllerManagement.CpFlight.Capture.OpenFolder")}
                    </Button>
                  </div>
                </div>
              )}

              {stored && stored.Problems.length > 0 && isOpen && (
                <div role="alert" className="text-destructive text-sm">
                  <p>
                    {t("ControllerManagement.CpFlight.Problems.BackendRefused")}
                  </p>
                  <ul className="list-disc pl-5">
                    {stored.Problems.map((problem, index) => (
                      <li
                        key={`${problem.Code}-${problem.Name ?? ""}-${index}`}
                      >
                        {problem.Name &&
                          `${t("ControllerManagement.CpFlight.Problems.Panel", { name: problem.Name })} `}
                        {t(
                          `ControllerManagement.CpFlight.Problems.${problem.Code}`,
                          { detail: problem.Detail ?? "" },
                        )}
                      </li>
                    ))}
                  </ul>
                </div>
              )}
            </div>
          </div>

          <div className="flex flex-row items-center justify-between gap-4">
            <span className="text-muted-foreground text-sm">
              {problems.length > 0 &&
                t("ControllerManagement.CpFlight.Footer.ProblemCount", {
                  count: problems.length,
                })}
            </span>
            <div className="flex flex-row gap-2">
              {isDirty && (
                <Button variant="outline" onClick={requestClose}>
                  {t("ControllerManagement.CpFlight.Footer.Cancel")}
                </Button>
              )}
              <Button
                disabled={!isDirty || problems.length > 0 || isApplying}
                onClick={applyChanges}
              >
                {t("ControllerManagement.CpFlight.Footer.Apply")}
              </Button>
            </div>
          </div>
        </DialogContent>
      </Dialog>

      <ConfirmationDialog
        open={isDiscardConfirmationOpen}
        onOpenChange={setIsDiscardConfirmationOpen}
        title={t("ControllerManagement.CpFlight.Discard.Title")}
        description={t("ControllerManagement.CpFlight.Discard.Description")}
        keepEditingLabel={t("ControllerManagement.CpFlight.Discard.Keep")}
        discardChangesLabel={t("ControllerManagement.CpFlight.Discard.Discard")}
        keepEditing={() => setIsDiscardConfirmationOpen(false)}
        discardChanges={closeDialog}
      />
    </>
  )
}

export default CpFlightSettingsDialog
