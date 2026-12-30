export type Answers = Record<string, unknown>

/** The survey state right after an event: the answers and the page shown. */
export interface Step {
  data: Answers
  pageNo: number
}

interface CommandBase {
  seq: number
  /** Client time, ISO 8601. */
  at: string
  /**
   * A code for the browser that sent the event, set by the server. Null on events from
   * before signatures were stored.
   */
  visitor?: string | null
  /** This browser sent the event. Set by the server; see `historyUsers`. */
  mine?: boolean
}

/**
 * One respondent interaction, as the API names it. The log is append-only: a jump back is
 * a new `JumpTo` command, never a deletion. Backend/src/FormBuilder.FormApi/Data/FormEventFold.cs
 * mirrors `fold`, and both read testdata/respondent-commands.json, so change them together.
 */
export type RespondentCommand = CommandBase &
  (
    | { command: 'StartForm'; payload: { data: Answers; pageNo: number; formHash: string } }
    | {
        command: 'ChangeAnswer'
        // title and derived are for display only; fold ignores them.
        payload: { name: string; value?: unknown; title?: string; derived?: boolean }
      }
    | { command: 'ChangePage'; payload: { pageNo: number } }
    | { command: 'JumpTo'; payload: { toSeq: number } }
    | { command: 'CompleteForm'; payload: Record<string, never> }
    // A later page load resumed the log; `StartForm` marks the first one.
    | { command: 'OpenForm'; payload: Record<string, never> }
    // The page unloaded or the respondent left the survey. Best effort: sent by beacon.
    | { command: 'CloseForm'; payload: Record<string, never> }
  )

export type CommandName = RespondentCommand['command']
export type PayloadOf<T extends CommandName> = Extract<RespondentCommand, { command: T }>['payload']

/** The state after each event: `fold(events)[i]` belongs to `events[i]`. */
export function fold(events: readonly RespondentCommand[]): Step[] {
  const bySeq = new Map<number, Step>()
  const steps: Step[] = []
  let cur: Step = { data: {}, pageNo: 0 }
  for (const e of events) {
    switch (e.command) {
      case 'StartForm':
        cur = { data: structuredClone(e.payload.data), pageNo: e.payload.pageNo }
        break
      case 'ChangeAnswer': {
        const data = { ...cur.data }
        if (isEmpty(e.payload.value)) delete data[e.payload.name]
        else data[e.payload.name] = structuredClone(e.payload.value)
        cur = { ...cur, data }
        break
      }
      case 'ChangePage':
        cur = { ...cur, pageNo: e.payload.pageNo }
        break
      case 'JumpTo':
        // A jump to an unknown or later seq keeps the state, so a damaged log still replays.
        cur = bySeq.get(e.payload.toSeq) ?? cur
        break
      case 'CompleteForm':
      case 'OpenForm':
      case 'CloseForm':
        break
    }
    bySeq.set(e.seq, cur)
    steps.push(cur)
  }
  return steps
}

/**
 * SurveyJS removes an answer set to an empty value from `model.data`, so the fold does
 * too. JSON drops undefined, so a stored clear arrives without a value or as null.
 */
export function isEmpty(value: unknown): boolean {
  if (value === undefined || value === null || value === '') return true
  if (Array.isArray(value)) return value.length === 0
  return typeof value === 'object' && Object.keys(value).length === 0
}

/** The next event in the log: seq follows the last one, `at` is now. */
export function nextCommand<T extends CommandName>(
  events: readonly RespondentCommand[],
  command: T,
  payload: PayloadOf<T>,
  now: Date = new Date(),
): RespondentCommand {
  const seq = events.length ? events[events.length - 1].seq + 1 : 0
  return { seq, at: now.toISOString(), command, payload } as RespondentCommand
}

/**
 * The value changes that turn `expected` into `actual`. SurveyJS recomputes expressions
 * after a restore, so the model can differ from the step it was given; logging the
 * difference keeps fold(log) equal to the model.
 */
export function diffAnswers(
  expected: Answers,
  actual: Answers,
): { name: string; value?: unknown }[] {
  const names = new Set([...Object.keys(expected), ...Object.keys(actual)])
  return [...names]
    .filter((n) => canonicalJson(expected[n]) !== canonicalJson(actual[n]))
    .map((name) => (actual[name] === undefined ? { name } : { name, value: actual[name] }))
}

/** Key order does not change the hash, so a form read back from jsonb hashes the same. */
export function formHash(json: unknown): string {
  // FNV-1a, 32 bit: enough to notice that a form changed, not a security hash.
  let h = 0x811c9dc5
  for (const ch of canonicalJson(json)) {
    h ^= ch.charCodeAt(0)
    h = Math.imul(h, 0x01000193) >>> 0
  }
  return h.toString(16).padStart(8, '0')
}

/** JSON with sorted keys and without undefined, to compare values. */
export function canonicalJson(value: unknown): string {
  if (Array.isArray(value)) return `[${value.map(canonicalJson).join(',')}]`
  if (value && typeof value === 'object') {
    const entries = Object.entries(value as Record<string, unknown>)
      .filter(([, v]) => v !== undefined)
      .sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))
    return `{${entries.map(([k, v]) => `${JSON.stringify(k)}:${canonicalJson(v)}`).join(',')}}`
  }
  return JSON.stringify(value) ?? 'null'
}

function isFile(value: unknown): value is { name: string; content: string } {
  const file = value as { name?: unknown; content?: unknown }
  return typeof file.name === 'string' && typeof file.content === 'string'
}

/** A short, readable answer for the history panel. */
export function formatValue(value: unknown, max = 40): string {
  let text: string
  if (value === undefined || value === null || value === '') text = 'cleared'
  else if (typeof value === 'boolean') text = value ? 'Yes' : 'No'
  else if (Array.isArray(value)) text = value.map((v) => formatValue(v, Infinity)).join(', ')
  // A file: its name, not megabytes of content.
  else if (isFile(value)) text = value.name
  else if (typeof value === 'object') text = JSON.stringify(value)
  else text = String(value)
  return text.length > max ? `${text.slice(0, max - 3)}...` : text
}

/** The codes of the browsers in a log, in order of appearance. */
export function browserCodes(events: readonly RespondentCommand[]): string[] {
  return [...new Set(events.flatMap((e) => e.visitor || []))]
}

/**
 * A short label and detail for one event, or undefined for events a person need not
 * see: `JumpTo` (the history graph draws it) and derived answers.
 */
export function describeCommand(
  e: RespondentCommand,
): { label: string; detail: string } | undefined {
  switch (e.command) {
    case 'StartForm':
      return { label: 'Start', detail: '' }
    case 'ChangeAnswer':
      // Expression results change with every answer they read; listing them is noise.
      if (e.payload.derived) return undefined
      return { label: e.payload.title || e.payload.name, detail: formatValue(e.payload.value) }
    case 'ChangePage':
      return { label: `Page ${e.payload.pageNo + 1}`, detail: '' }
    case 'JumpTo':
      return undefined
    case 'CompleteForm':
      return { label: 'Completed', detail: '' }
    case 'OpenForm':
      return { label: 'Opened', detail: '' }
    case 'CloseForm':
      return { label: 'Closed', detail: '' }
  }
}
