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
  getSides,
  getSuggestedConnection,
  getUsableConnectionType,
  isSameSettings,
  supportsConnection,
} from "@/lib/cpflight"
import { useAppMessage } from "@/lib/hooks/appMessage"
import messageExchange from "@/lib/messageExchange"
import {
  CpFlightCaptureStatus,
  CpFlightCaptureUpdate,
  CpFlightChecklistStep,
  CpFlightChecklistUpdate,
  CpFlightConnectionType,
  CpFlightEndpoint,
  CpFlightOutputTestResult,
  CpFlightSettingsUpdate,
  CpFlightSideOption,
} from "@/types/cpflight"
import { IconTrash } from "@tabler/icons-react"
import { useEffect, useRef, useState } from "react"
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

/** What the owner is testing: a capturing panel itself (empty module id), or a module connected to it */
type CaptureTarget = {
  endpoint: CpFlightEndpoint
  moduleId: string
  name: string
}

/** The key of a target in the checklist progress and the output tests */
const targetKey = (target: CaptureTarget) =>
  target.moduleId === ""
    ? panelKey(target.endpoint)
    : `${panelKey(target.endpoint)}|${target.moduleId}`

/** The key of the steps the backend sent: they are the same for every panel of one model */
const stepsKey = (model: string, moduleId?: string) =>
  moduleId ? `${model}|${moduleId}` : model

const targetStepsKey = (target: CaptureTarget) =>
  stepsKey(target.endpoint.Model, target.moduleId)

/** The part of a command that says which panel or module it is for */
const targetPayload = (target: CaptureTarget) => ({
  Model: target.endpoint.Model,
  Name: target.endpoint.Name,
  ...(target.moduleId === "" ? {} : { ModuleId: target.moduleId }),
})

/** The start of a note in the capture file, which names the module when there is one */
const notePrefix = (target: CaptureTarget) =>
  target.moduleId === "" ? "" : `${target.moduleId} `

type StepOutcome = "done" | "skipped"

/** Where one panel is in the guided output test */
type OutputTestState = {
  active: boolean
  /** The LED that is switched on now */
  index: number
  finished: boolean
  /** Why the backend refused to switch a LED: "ConfigRunning", "NoPanel", "NotReady" or "NotAllowed" */
  refusal?: string
}

const idleOutputTest: OutputTestState = {
  active: false,
  index: 0,
  finished: false,
}

/** One step of the output test: a LED to switch on, or a value to show in a seven-segment window */
type OutputTestStep =
  | { kind: "Led"; id: string; label: string }
  | {
      kind: "Display"
      id: string
      label: string
      value: string
      /** Outputs the test sets first so the window can show the value */
      prerequisites: string[]
    }

/** How a step is named in the capture file: the LED id, or the window and its value */
const outputStepText = (step: OutputTestStep) =>
  step.kind === "Display" ? `${step.label} ${step.value}` : step.label

type CaptureWindowSwitchesProps = {
  panelName: string
  outputs: string[]
  /** False while the capture is not writing: the switches would leave no note */
  enabled: boolean
  /** Why the backend refused the last request, if it did */
  refusal?: string
  onSwitch: (outputId: string, on: boolean) => void
}

/**
 * Switches for the windows that only report a knob turn while they are on (for example the V/S window). The owner
 * switches the window on here, then turns the knob and marks it in the note box. Each press is written to the capture
 * file by the backend.
 */
const CaptureWindowSwitches = ({
  panelName,
  outputs,
  enabled,
  refusal,
  onSwitch,
}: CaptureWindowSwitchesProps) => {
  const { t } = useTranslation("controller-management")
  const base = "ControllerManagement.CpFlight.Capture.Windows"

  return (
    <div
      className="border-border flex flex-col gap-2 rounded-md border p-2"
      data-testid="cpflight-capture-windows"
    >
      <span className="text-sm font-semibold">{t(`${base}.Title`)}</span>
      <span className="text-muted-foreground text-sm">{t(`${base}.Hint`)}</span>
      {refusal && (
        <span role="alert" className="text-destructive text-sm">
          {t(
            `ControllerManagement.CpFlight.Capture.OutputTest.Refused.${refusal}`,
          )}
        </span>
      )}
      {outputs.map((output) => (
        <div key={output} className="flex flex-row items-center gap-2">
          <span className="min-w-28 text-sm">{output}</span>
          <Button
            variant="outline"
            size="sm"
            disabled={!enabled}
            aria-label={t(`${base}.OnFor`, { output, name: panelName })}
            onClick={() => onSwitch(output, true)}
          >
            {t(`${base}.On`)}
          </Button>
          <Button
            variant="outline"
            size="sm"
            disabled={!enabled}
            aria-label={t(`${base}.OffFor`, { output, name: panelName })}
            onClick={() => onSwitch(output, false)}
          >
            {t(`${base}.Off`)}
          </Button>
        </div>
      ))}
    </div>
  )
}

type CaptureOutputTestProps = {
  panelName: string
  steps: OutputTestStep[]
  test: OutputTestState
  /** False while the capture is not writing: the answers would add no note */
  enabled: boolean
  onStart: () => void
  onAnswer: (
    index: number,
    outcome: "lit" | "not lit" | "other" | "yes" | "no",
    note?: string,
  ) => void
  onStop: () => void
}

/**
 * The guided output test of a capturing panel: switches one LED of the device file on at a time and asks whether it
 * lights. Each answer is written to the capture file next to the command that was sent. Starting needs a deliberate
 * press, because the commands go to the real panel.
 */
const CaptureOutputTest = ({
  panelName,
  steps,
  test,
  enabled,
  onStart,
  onAnswer,
  onStop,
}: CaptureOutputTestProps) => {
  const { t } = useTranslation("controller-management")
  const base = "ControllerManagement.CpFlight.Capture.OutputTest"
  const step = test.active ? steps[test.index] : undefined
  // The step whose "No" is waiting for the owner's note about what the window showed
  const [noteFor, setNoteFor] = useState<number | null>(null)
  const [note, setNote] = useState("")
  const isNoting = step?.kind === "Display" && noteFor === test.index
  const submitNote = () => {
    onAnswer(test.index, "no", note.trim())
    setNoteFor(null)
    setNote("")
  }

  return (
    <div
      className="border-border flex flex-col gap-2 rounded-md border p-2"
      data-testid="cpflight-capture-output-test"
    >
      <span className="text-sm font-semibold">{t(`${base}.Title`)}</span>
      {step === undefined ? (
        <>
          <span className="text-muted-foreground text-sm">
            {t(`${base}.Warning`)}
          </span>
          {test.refusal && (
            <span role="alert" className="text-destructive text-sm">
              {t(`${base}.Refused.${test.refusal}`)}
            </span>
          )}
          {test.finished && (
            <span role="status" className="text-sm">
              {t(`${base}.Finished`)}
            </span>
          )}
          <div>
            <Button
              variant="outline"
              size="sm"
              disabled={!enabled}
              aria-label={t(`${base}.StartFor`, { name: panelName })}
              onClick={onStart}
            >
              {t(`${base}.Start`)}
            </Button>
          </div>
        </>
      ) : (
        <>
          <span className="text-muted-foreground text-sm">
            {t(`${base}.Progress`, {
              current: test.index + 1,
              total: steps.length,
            })}
          </span>
          <span className="text-sm">
            {step.kind === "Display"
              ? t(`${base}.InstructionDisplay`, {
                  label: step.label,
                  value: step.value,
                })
              : t(`${base}.Instruction`, { label: step.label })}
          </span>
          {step.kind === "Display" && (
            <span className="text-muted-foreground text-sm">
              {t(`${base}.DisplayHint`)}
              {step.prerequisites.length > 0 &&
                ` ${t(`${base}.Prerequisites`, { outputs: step.prerequisites.join(", ") })}`}
            </span>
          )}
          {isNoting && (
            <div className="flex flex-row items-center gap-2">
              <Input
                autoFocus
                value={note}
                placeholder={t(`${base}.NotePlaceholder`)}
                aria-label={t(`${base}.NoteLabel`, { name: panelName })}
                onChange={(event) => setNote(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key === "Enter") submitNote()
                }}
              />
              <Button
                size="sm"
                disabled={!enabled}
                aria-label={t(`${base}.NoteSaveFor`, { name: panelName })}
                onClick={submitNote}
              >
                {t(`${base}.NoteSave`)}
              </Button>
            </div>
          )}
          <div className="flex flex-row gap-2">
            {step.kind === "Led" && (
              <>
                <Button
                  size="sm"
                  disabled={!enabled}
                  aria-label={t(`${base}.LitFor`, { name: panelName })}
                  onClick={() => onAnswer(test.index, "lit")}
                >
                  {t(`${base}.Lit`)}
                </Button>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={!enabled}
                  aria-label={t(`${base}.NotLitFor`, { name: panelName })}
                  onClick={() => onAnswer(test.index, "not lit")}
                >
                  {t(`${base}.NotLit`)}
                </Button>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={!enabled}
                  aria-label={t(`${base}.OtherFor`, { name: panelName })}
                  onClick={() => onAnswer(test.index, "other")}
                >
                  {t(`${base}.Other`)}
                </Button>
              </>
            )}
            {step.kind === "Display" && !isNoting && (
              <>
                <Button
                  size="sm"
                  disabled={!enabled}
                  aria-label={t(`${base}.YesFor`, { name: panelName })}
                  onClick={() => onAnswer(test.index, "yes")}
                >
                  {t(`${base}.Yes`)}
                </Button>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={!enabled}
                  aria-label={t(`${base}.NoFor`, { name: panelName })}
                  onClick={() => setNoteFor(test.index)}
                >
                  {t(`${base}.No`)}
                </Button>
              </>
            )}
            <Button
              variant="ghost"
              size="sm"
              aria-label={t(`${base}.StopFor`, { name: panelName })}
              onClick={() => {
                setNoteFor(null)
                setNote("")
                onStop()
              }}
            >
              {t(`${base}.Stop`)}
            </Button>
          </div>
        </>
      )}
    </div>
  )
}

/** How far one target is, for the list of panels to test */
type TargetProgress = {
  target: CaptureTarget
  key: string
  /** The step the owner is at; the number of steps or more means finished */
  index: number
  total: number
  skipped: number
  /** Undefined when the target has no outputs to test */
  outputsTested?: boolean
}

const isTargetFinished = (progress: TargetProgress) =>
  progress.index >= progress.total && progress.outputsTested !== false

type CaptureTargetListProps = {
  progress: TargetProgress[]
  selectedKey: string
  onSelect: (target: CaptureTarget) => void
}

/** The panels that can be tested over one connection, with how far each one is. A click chooses the one to test */
const CaptureTargetList = ({
  progress,
  selectedKey,
  onSelect,
}: CaptureTargetListProps) => {
  const { t } = useTranslation("controller-management")
  const base = "ControllerManagement.CpFlight.Capture.Targets"
  const position = progress.findIndex((entry) => entry.key === selectedKey)
  // The first unfinished one below the chosen one; after the last one it starts again at the top
  const next = [
    ...progress.slice(position + 1),
    ...progress.slice(0, Math.max(position, 0)),
  ].find((entry) => !isTargetFinished(entry))
  // The output test is not waited for: it is refused while a config runs
  const areStepsDone =
    position >= 0 && progress[position].index >= progress[position].total

  const statusOf = (entry: TargetProgress) => {
    if (entry.total === 0) return t(`${base}.NoSteps`)
    if (entry.index >= entry.total)
      return entry.skipped > 0
        ? t(`${base}.FinishedSkipped`, { skipped: entry.skipped })
        : t(`${base}.Finished`)
    if (entry.index === 0) return t(`${base}.NotStarted`)
    return t(`${base}.Progress`, {
      current: entry.index + 1,
      total: entry.total,
    })
  }

  return (
    <div className="flex flex-col gap-1" data-testid="cpflight-capture-targets">
      <span className="text-sm font-semibold">{t(`${base}.Title`)}</span>
      <span className="text-muted-foreground text-sm">{t(`${base}.Hint`)}</span>
      {progress.map((entry) => (
        <Button
          key={entry.key}
          variant={entry.key === selectedKey ? "secondary" : "ghost"}
          size="sm"
          className="justify-between"
          aria-pressed={entry.key === selectedKey}
          onClick={() => onSelect(entry.target)}
        >
          <span>{entry.target.name}</span>
          <span className="text-muted-foreground font-normal">
            {statusOf(entry)}
            {entry.outputsTested !== undefined &&
              ` · ${t(`${base}.${entry.outputsTested ? "OutputsTested" : "OutputsToTest"}`)}`}
          </span>
        </Button>
      ))}
      {areStepsDone && next && (
        <div>
          <Button size="sm" onClick={() => onSelect(next.target)}>
            {t(`${base}.Next`, { name: next.target.name })}
          </Button>
        </div>
      )}
      {progress.every(isTargetFinished) && (
        <span role="status" className="text-sm font-semibold">
          {t(`${base}.AllFinished`)}
        </span>
      )}
    </div>
  )
}

type CaptureChecklistProps = {
  panelName: string
  steps: CpFlightChecklistStep[]
  /** The step shown now; the number of steps or more means the list is finished */
  index: number
  /** False while the capture is not writing: the buttons would add no note */
  enabled: boolean
  onDone: (index: number) => void
  onSkip: (index: number) => void
  onGoTo: (index: number) => void
}

/**
 * The guided checklist of a capturing panel: one control at a time. Done and Skip each write a note to the capture
 * file ("STEP 3/41 Button N1: done"), so the traffic before the note belongs to that control.
 */
const CaptureChecklist = ({
  panelName,
  steps,
  index,
  enabled,
  onDone,
  onSkip,
  onGoTo,
}: CaptureChecklistProps) => {
  const { t } = useTranslation("controller-management")
  const finished = index >= steps.length
  const step = finished ? null : steps[index]

  return (
    <div
      className="border-border flex flex-col gap-2 rounded-md border p-2"
      data-testid="cpflight-capture-checklist"
    >
      <span className="text-sm font-semibold">
        {t("ControllerManagement.CpFlight.Capture.Checklist.Title")}
      </span>
      {step === null ? (
        <span role="status" className="text-sm">
          {t("ControllerManagement.CpFlight.Capture.Checklist.Finished")}
        </span>
      ) : (
        <>
          <span className="text-muted-foreground text-sm">
            {t("ControllerManagement.CpFlight.Capture.Checklist.Progress", {
              current: index + 1,
              total: steps.length,
            })}
          </span>
          <span className="text-sm">
            {t(
              `ControllerManagement.CpFlight.Capture.Checklist.Instruction.${step.Kind}`,
              {
                label: step.Label,
                positions: (step.Positions ?? []).join(", "),
                value:
                  step.Value ||
                  t("ControllerManagement.CpFlight.Capture.Checklist.AnyValue"),
                number: step.Count ?? 0,
              },
            )}
          </span>
          {step.Kind === "Knob" &&
            ((step.BeforeTest?.length ?? 0) > 0 || !!step.StartValue) && (
              <span
                className="text-muted-foreground text-sm"
                data-testid="cpflight-capture-prepared"
              >
                {(step.BeforeTest?.length ?? 0) > 0 &&
                  `${t("ControllerManagement.CpFlight.Capture.Checklist.Prepared", { outputs: (step.BeforeTest ?? []).join(", ") })} `}
                {!!step.StartValue &&
                  t(
                    "ControllerManagement.CpFlight.Capture.Checklist.PreparedValue",
                    { value: step.StartValue },
                  )}
              </span>
            )}
        </>
      )}
      <div className="flex flex-row gap-2">
        <Button
          variant="outline"
          size="sm"
          disabled={index <= 0}
          aria-label={t(
            "ControllerManagement.CpFlight.Capture.Checklist.PreviousFor",
            { name: panelName },
          )}
          onClick={() => onGoTo(index - 1)}
        >
          {t("ControllerManagement.CpFlight.Capture.Checklist.Previous")}
        </Button>
        <Button
          size="sm"
          disabled={!enabled || finished}
          aria-label={t(
            "ControllerManagement.CpFlight.Capture.Checklist.DoneFor",
            { name: panelName },
          )}
          onClick={() => onDone(index)}
        >
          {t("ControllerManagement.CpFlight.Capture.Checklist.Done")}
        </Button>
        <Button
          variant="outline"
          size="sm"
          disabled={!enabled || finished}
          aria-label={t(
            "ControllerManagement.CpFlight.Capture.Checklist.SkipFor",
            { name: panelName },
          )}
          onClick={() => onSkip(index)}
        >
          {t("ControllerManagement.CpFlight.Capture.Checklist.Skip")}
        </Button>
      </div>
    </div>
  )
}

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

  // The guided checklist of each model (asked once per model), and the step each panel is at
  const [checklists, setChecklists] = useState<
    Record<string, CpFlightChecklistStep[]>
  >({})
  const [stepIndexes, setStepIndexes] = useState<Record<string, number>>({})
  // How each step ended, by target and step; going back and doing a step again replaces its outcome
  const [stepOutcomes, setStepOutcomes] = useState<
    Record<string, Record<number, StepOutcome>>
  >({})
  // The module the owner is testing, by panel; none means the panel itself
  const [selectedModules, setSelectedModules] = useState<
    Record<string, string>
  >({})
  const requestedChecklists = useRef<Set<string>>(new Set())

  // The LEDs the output test may switch, per model, and the test of each panel
  const [outputSteps, setOutputSteps] = useState<
    Record<string, OutputTestStep[]>
  >({})
  // The outputs the capture card may switch for an input capture, per model (from the device file)
  const [windowOutputs, setWindowOutputs] = useState<Record<string, string[]>>(
    {},
  )
  const [outputTests, setOutputTests] = useState<
    Record<string, OutputTestState>
  >({})
  // The panel whose Reset button was pressed last, for the confirmation in its row
  const [lastResetPanel, setLastResetPanel] = useState<string | null>(null)

  // Inputs of the "add a panel" form
  const [newType, setNewType] = useState<CpFlightConnectionType>("Serial")
  const [newModel, setNewModel] = useState("")
  const [newSide, setNewSide] = useState("")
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
    // The default model of the configuration file starts the form; its catalogue defaults fill the TCP/IP fields
    const startModel =
      update.Models.find((option) => option.Model === newModel) ??
      update.Models.find((option) => option.Model === update.DefaultModel) ??
      update.Models[0]
    setNewModel((current) => current || startModel?.Model || "")
    if (startModel)
      setNewType((current) =>
        getUsableConnectionType(update.Models, startModel.Model, current),
      )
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

  useAppMessage("CpFlightChecklistUpdate", (message: { payload: unknown }) => {
    const update = message.payload as CpFlightChecklistUpdate
    setChecklists((current) => ({
      ...current,
      [stepsKey(update.Model, update.ModuleId)]: update.Steps ?? [],
    }))
    setWindowOutputs((current) => ({
      ...current,
      [stepsKey(update.Model, update.ModuleId)]: update.WindowOutputs ?? [],
    }))
    setOutputSteps((current) => ({
      ...current,
      [stepsKey(update.Model, update.ModuleId)]: [
        ...(update.OutputSteps ?? []).map(
          (step): OutputTestStep => ({
            kind: "Led",
            id: step.Label,
            label: step.Label,
          }),
        ),
        ...(update.DisplaySteps ?? []).map(
          (step): OutputTestStep => ({
            kind: "Display",
            id: step.DisplayId,
            label: step.Label,
            value: step.Value,
            prerequisites: step.Prerequisites ?? [],
          }),
        ),
      ],
    }))
  })

  // The backend refuses a LED while a config runs or the panel is not ready: the test stops and says why
  useAppMessage("CpFlightOutputTestResult", (message: { payload: unknown }) => {
    const result = message.payload as CpFlightOutputTestResult
    if (result.Result === "Ok") return
    setOutputTests((current) => ({
      ...current,
      [result.ModuleId
        ? `${panelKey(result)}|${result.ModuleId}`
        : panelKey(result)]: {
        active: false,
        index: 0,
        finished: false,
        refusal: result.Result,
      },
    }))
  })

  const capturingEndpoints = (stored?.Endpoints ?? []).filter(
    (endpoint) => endpoint.CaptureTraffic,
  )

  /** What can be tested over the connection of a panel: the panel itself, then the modules connected to it */
  const targetsOf = (endpoint: CpFlightEndpoint): CaptureTarget[] => {
    const status = captures.find(
      (capture) => panelKey(capture) === panelKey(endpoint),
    )
    return [
      {
        endpoint,
        moduleId: "",
        name: `${endpoint.Model} ${endpoint.Name}`,
      },
      ...(status?.Modules ?? []).map((module) => ({
        endpoint,
        moduleId: module.Id,
        name: module.Name,
      })),
    ]
  }

  /** The target the owner chose; the panel itself when the module is not connected (any more) */
  const selectedTargetOf = (endpoint: CpFlightEndpoint) => {
    const targets = targetsOf(endpoint)
    const moduleId = selectedModules[panelKey(endpoint)] ?? ""
    return targets.find((target) => target.moduleId === moduleId) ?? targets[0]
  }

  const progressOf = (target: CaptureTarget): TargetProgress => {
    const key = targetKey(target)
    const outputs = outputSteps[targetStepsKey(target)] ?? []
    return {
      target,
      key,
      index: stepIndexes[key] ?? 0,
      total: checklists[targetStepsKey(target)]?.length ?? 0,
      skipped: Object.values(stepOutcomes[key] ?? {}).filter(
        (outcome) => outcome === "skipped",
      ).length,
      outputsTested:
        outputs.length === 0 ? undefined : outputTests[key]?.finished === true,
    }
  }

  // Ask for the checklist of a model once, when a panel of that model is stored as capturing, and of each module once,
  // when it is connected. The text is what the effect depends on: the list itself is a new one on every render.
  const neededChecklists = JSON.stringify(
    capturingEndpoints
      .flatMap(targetsOf)
      .map((target) => [target.endpoint.Model, target.moduleId]),
  )
  useEffect(() => {
    if (!isOpen) return
    const needed = JSON.parse(neededChecklists) as [string, string][]
    needed.forEach(([model, moduleId]) => {
      const key = stepsKey(model, moduleId)
      if (requestedChecklists.current.has(key)) return
      requestedChecklists.current.add(key)
      messageExchange.publish({
        key: "CommandRequestCpFlightChecklist",
        payload: {
          Model: model,
          ...(moduleId === "" ? {} : { ModuleId: moduleId }),
        },
      })
    })
  }, [isOpen, neededChecklists])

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

  /** The capture steps that switch a window on for the owner: knob steps whose window has outputs or a start value */
  const preparesWindow = (step: CpFlightChecklistStep | undefined) =>
    step?.Kind === "Knob" &&
    !!step.DisplayId &&
    ((step.BeforeTest?.length ?? 0) > 0 || !!step.StartValue)

  /** Asks the backend to prepare or clear the window of a knob step; nothing is sent for a step that prepares nothing */
  const prepareStepWindow = (
    target: CaptureTarget,
    step: CpFlightChecklistStep | undefined,
    prepare: boolean,
  ) => {
    if (!step || !preparesWindow(step)) return
    messageExchange.publish({
      key: "CommandPrepareCpFlightWindow",
      payload: {
        ...targetPayload(target),
        DisplayId: step.DisplayId ?? "",
        Prepare: prepare,
      },
    })
  }

  /** The step the owner is on now in the checklist of a panel, when it is a knob step that prepares its window */
  const currentWindowStep = (target: CaptureTarget) => {
    const step =
      checklists[targetStepsKey(target)]?.[stepIndexes[targetKey(target)] ?? 0]
    return preparesWindow(step) ? step : undefined
  }

  const openDialog = () => {
    setIsOpen(true)
    // The backend answers with the settings and a fresh list of serial ports
    messageExchange.publish({
      key: "CommandRequestCpFlightSettings",
      payload: {},
    })
    // The checklist stays where it was, so a knob step that was cleared when the dialog closed is prepared again
    capturingEndpoints
      .map(selectedTargetOf)
      .forEach((target) =>
        prepareStepWindow(target, currentWindowStep(target), true),
      )
  }

  /** Tells the backend to put the LEDs of every running output test back, and to clear the window of a knob step */
  const endAllOutputTests = () => {
    ;(stored?.Endpoints ?? []).map(selectedTargetOf).forEach((target) => {
      const isTesting = outputTests[targetKey(target)]?.active === true
      if (!isTesting && !currentWindowStep(target)) return
      messageExchange.publish({
        key: "CommandEndCpFlightOutputTest",
        payload: targetPayload(target),
      })
    })
    // A finished test stays finished, so the list of panels still says so when the dialog opens again
    setOutputTests((current) =>
      Object.fromEntries(
        Object.entries(current).filter(([, test]) => test.finished),
      ),
    )
  }

  const closeDialog = () => {
    endAllOutputTests()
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

  /** Writes the checklist step as a note (in English: the file is read by the developers) and moves on */
  const finishStep = (
    target: CaptureTarget,
    steps: CpFlightChecklistStep[],
    index: number,
    outcome: StepOutcome,
  ) => {
    const step = steps[index]
    messageExchange.publish({
      key: "CommandAddCpFlightCaptureMark",
      payload: {
        ...targetPayload(target),
        Text: `STEP ${notePrefix(target)}${index + 1}/${steps.length} ${step.Kind} ${step.Label}${step.Value ? ` ${step.Value}` : ""}: ${outcome}`,
      },
    })
    const key = targetKey(target)
    setStepOutcomes((current) => ({
      ...current,
      [key]: { ...current[key], [index]: outcome },
    }))
    goToStep(target, steps, index, index + 1)
  }

  /** Moves the checklist of a panel to another step: the window of the step left is cleared, the next one is prepared */
  const goToStep = (
    target: CaptureTarget,
    steps: CpFlightChecklistStep[],
    from: number,
    to: number,
  ) => {
    prepareStepWindow(target, steps[from], false)
    prepareStepWindow(target, steps[to], true)
    setStepIndexes({ ...stepIndexes, [targetKey(target)]: to })
  }

  /** Goes on with another panel or module: what was switched on for the one before is switched off first */
  const selectTarget = (target: CaptureTarget) => {
    const previous = selectedTargetOf(target.endpoint)
    if (targetKey(previous) === targetKey(target)) return
    if (outputTests[targetKey(previous)]?.active) stopOutputTest(previous)
    prepareStepWindow(previous, currentWindowStep(previous), false)
    prepareStepWindow(target, currentWindowStep(target), true)
    setSelectedModules({
      ...selectedModules,
      [panelKey(target.endpoint)]: target.moduleId,
    })
  }

  const resetPanel = (endpoint: CpFlightEndpoint) => {
    messageExchange.publish({
      key: "CommandResetCpFlightPanel",
      payload: { Model: endpoint.Model, Name: endpoint.Name },
    })
    // A reset ends the output test in the backend too, also the one of a module
    const running = targetsOf(endpoint)
      .map(targetKey)
      .filter((key) => outputTests[key] && !outputTests[key].finished)
    setOutputTests({
      ...outputTests,
      ...Object.fromEntries(running.map((key) => [key, idleOutputTest])),
    })
    setLastResetPanel(panelKey(endpoint))
  }

  /** Switches a LED, or shows the test value in a window. A window is put back when the test ends, not here */
  const showTestStep = (
    target: CaptureTarget,
    step: OutputTestStep,
    on: boolean,
  ) => {
    if (step.kind === "Display" && !on) return
    messageExchange.publish({
      key: "CommandSetCpFlightTestOutput",
      payload: {
        ...targetPayload(target),
        OutputId: step.id,
        On: on,
        ...(step.kind === "Display" ? { Value: step.value } : {}),
      },
    })
  }

  /** Switches a window output on or off for an input test. It stays as it is until the owner changes it again */
  const switchWindowOutput = (
    target: CaptureTarget,
    outputId: string,
    on: boolean,
  ) => {
    const key = targetKey(target)
    // A refusal shown for an earlier press is out of date now
    if (outputTests[key]?.refusal) {
      setOutputTests({ ...outputTests, [key]: idleOutputTest })
    }
    messageExchange.publish({
      key: "CommandSetCpFlightTestOutput",
      payload: {
        ...targetPayload(target),
        OutputId: outputId,
        On: on,
        LeaveAsIs: true,
      },
    })
  }

  const startOutputTest = (target: CaptureTarget, steps: OutputTestStep[]) => {
    setOutputTests({
      ...outputTests,
      [targetKey(target)]: { ...idleOutputTest, active: true },
    })
    showTestStep(target, steps[0], true)
  }

  /** Writes the owner's answer as a note, switches the LED off and moves to the next one (or ends the test) */
  const answerOutput = (
    target: CaptureTarget,
    steps: OutputTestStep[],
    index: number,
    outcome: "lit" | "not lit" | "other" | "yes" | "no",
    note?: string,
  ) => {
    const key = targetKey(target)
    messageExchange.publish({
      key: "CommandAddCpFlightCaptureMark",
      payload: {
        ...targetPayload(target),
        Text: `STEP out ${notePrefix(target)}${index + 1}/${steps.length} ${outputStepText(steps[index])}: ${outcome}${note ? ` - ${note}` : ""}`,
      },
    })
    showTestStep(target, steps[index], false)

    if (index + 1 < steps.length) {
      showTestStep(target, steps[index + 1], true)
      setOutputTests({
        ...outputTests,
        [key]: { ...idleOutputTest, active: true, index: index + 1 },
      })
    } else {
      stopOutputTest(target, true)
    }
  }

  const stopOutputTest = (target: CaptureTarget, finished = false) => {
    messageExchange.publish({
      key: "CommandEndCpFlightOutputTest",
      payload: targetPayload(target),
    })
    setOutputTests((current) => ({
      ...current,
      [targetKey(target)]: { ...idleOutputTest, finished },
    }))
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
  // The Ethernet CDU has no USB
  const canUseSerial = supportsConnection(models, newModel, "Serial")
  const newSides = getSides(models, newModel)
  const selectedNewSide = newSides.some((side) => side.Id === newSide)
    ? newSide
    : (newSides[0]?.Id ?? "")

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
    // A connection the new model does not have is replaced by one it has
    setNewType(getUsableConnectionType(models, model, newType))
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
    const endpoint = createEndpoint(
      draft.Endpoints,
      newModel,
      newType,
      {
        port: newPort,
        host: newHost,
        tcpPort: parsedNewTcpPort,
        connectTimeoutSeconds: parsedNewConnectTimeout,
      },
      selectedNewSide,
    )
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

  // The backend sends the names of the device file; the ones we know are translated
  const sideLabel = (side: CpFlightSideOption) =>
    t(`ControllerManagement.CpFlight.Sides.${side.Id}`, {
      defaultValue: side.Label,
    })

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
                    const sides = getSides(models, endpoint.Model)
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
                            variant="outline"
                            size="sm"
                            disabled={!endpoint.Enabled}
                            aria-label={t(
                              "ControllerManagement.CpFlight.Row.Reset",
                              { name: panelName },
                            )}
                            onClick={() => resetPanel(endpoint)}
                          >
                            {t("ControllerManagement.CpFlight.Row.ResetButton")}
                          </Button>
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
                        {sides.length > 0 && (
                          <Label className="flex flex-row items-center gap-2 text-sm">
                            {t("ControllerManagement.CpFlight.Row.Side")}
                            <select
                              className={selectClassName}
                              aria-label={t(
                                "ControllerManagement.CpFlight.Row.SideOf",
                                { name: panelName },
                              )}
                              value={endpoint.Side ?? sides[0].Id}
                              onChange={(event) =>
                                updateEndpoint(index, {
                                  Side: event.target.value,
                                })
                              }
                            >
                              {sides.map((side) => (
                                <option key={side.Id} value={side.Id}>
                                  {sideLabel(side)}
                                </option>
                              ))}
                            </select>
                          </Label>
                        )}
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
                        {lastResetPanel === panelKey(endpoint) && (
                          <span role="status" className="text-sm">
                            {t("ControllerManagement.CpFlight.Row.ResetSent")}
                          </span>
                        )}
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

                {newSides.length > 0 && (
                  <Label className="flex flex-col gap-1">
                    {t("ControllerManagement.CpFlight.Add.Side")}
                    <select
                      className={selectClassName}
                      value={selectedNewSide}
                      onChange={(event) => setNewSide(event.target.value)}
                    >
                      {newSides.map((side) => (
                        <option key={side.Id} value={side.Id}>
                          {sideLabel(side)}
                        </option>
                      ))}
                    </select>
                    <span className="text-muted-foreground text-sm font-normal">
                      {t("ControllerManagement.CpFlight.Add.SideHint")}
                    </span>
                  </Label>
                )}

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
                      <RadioGroupItem value="Serial" disabled={!canUseSerial} />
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
                  {!canUseSerial && (
                    <span className="text-muted-foreground text-sm">
                      {t("ControllerManagement.CpFlight.Add.TcpOnly")}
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
                      const progress = targetsOf(endpoint).map(progressOf)
                      const selected = selectedTargetOf(endpoint)
                      const selectedKey = targetKey(selected)
                      const selectedSteps = targetStepsKey(selected)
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
                          {progress.length > 1 && (
                            <CaptureTargetList
                              progress={progress}
                              selectedKey={selectedKey}
                              onSelect={selectTarget}
                            />
                          )}
                          {(checklists[selectedSteps]?.length ?? 0) > 0 && (
                            <CaptureChecklist
                              panelName={selected.name}
                              steps={checklists[selectedSteps]}
                              index={stepIndexes[selectedKey] ?? 0}
                              enabled={canMark}
                              onDone={(index) =>
                                finishStep(
                                  selected,
                                  checklists[selectedSteps],
                                  index,
                                  "done",
                                )
                              }
                              onSkip={(index) =>
                                finishStep(
                                  selected,
                                  checklists[selectedSteps],
                                  index,
                                  "skipped",
                                )
                              }
                              onGoTo={(index) =>
                                goToStep(
                                  selected,
                                  checklists[selectedSteps],
                                  stepIndexes[selectedKey] ?? 0,
                                  index,
                                )
                              }
                            />
                          )}
                          {(outputSteps[selectedSteps]?.length ?? 0) > 0 && (
                            <CaptureOutputTest
                              panelName={selected.name}
                              steps={outputSteps[selectedSteps]}
                              test={outputTests[selectedKey] ?? idleOutputTest}
                              enabled={canMark}
                              onStart={() =>
                                startOutputTest(
                                  selected,
                                  outputSteps[selectedSteps],
                                )
                              }
                              onAnswer={(index, outcome, note) =>
                                answerOutput(
                                  selected,
                                  outputSteps[selectedSteps],
                                  index,
                                  outcome,
                                  note,
                                )
                              }
                              onStop={() => stopOutputTest(selected)}
                            />
                          )}
                          {(windowOutputs[selectedSteps]?.length ?? 0) > 0 && (
                            <CaptureWindowSwitches
                              panelName={selected.name}
                              outputs={windowOutputs[selectedSteps]}
                              enabled={canMark}
                              refusal={outputTests[selectedKey]?.refusal}
                              onSwitch={(outputId, on) =>
                                switchWindowOutput(selected, outputId, on)
                              }
                            />
                          )}
                          {!!status?.FileName && (
                            <span
                              className="text-sm"
                              data-testid="cpflight-capture-file"
                            >
                              {t(
                                "ControllerManagement.CpFlight.Capture.SendFile",
                                { file: status.FileName },
                              )}
                            </span>
                          )}
                        </div>
                      )
                    },
                  )}
                </div>
              )}

              {/* Outside the capture section: a file is complete, and ready to send, only after capture is switched off. */}
              {stored && stored.Endpoints.length > 0 && (
                <div className="flex flex-row items-center gap-3">
                  <Button variant="outline" onClick={openCaptureFolder}>
                    {t("ControllerManagement.CpFlight.Capture.OpenFolder")}
                  </Button>
                  {!stored.Endpoints.some((e) => e.CaptureTraffic) && (
                    <span className="text-muted-foreground text-sm">
                      {t("ControllerManagement.CpFlight.Capture.FolderHint")}
                    </span>
                  )}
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
