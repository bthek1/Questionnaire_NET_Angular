export type Answers = Record<string, unknown>

/** The survey state right after an event: the answers and the page shown. */
export interface Step {
  data: Answers
  pageNo: number
}

interface EventBase {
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
 * One respondent interaction. The log is append-only: a jump back is a new `jumped`
 * event, never a deletion. Backend/src/FormBuilder.FormApi/Data/FormEventFold.cs mirrors
 * `fold`, and both read testdata/form-events.json, so change them together.
 */
export type FormEvent = EventBase &
  (
    | { type: 'started'; payload: { data: Answers; pageNo: number; formHash: string } }
    | {
        type: 'value_changed'
        // title and derived are for display only; fold ignores them.
        payload: { name: string; value?: unknown; title?: string; derived?: boolean }
      }
    | { type: 'page_changed'; payload: { pageNo: number } }
    | { type: 'jumped'; payload: { toSeq: number } }
    | { type: 'completed'; payload: Record<string, never> }
    // A later page load resumed the log; `started` marks the first one.
    | { type: 'opened'; payload: Record<string, never> }
    // The page unloaded or the respondent left the survey. Best effort: sent by beacon.
    | { type: 'closed'; payload: Record<string, never> }
  )

export type FormEventType = FormEvent['type']
export type PayloadOf<T extends FormEventType> = Extract<FormEvent, { type: T }>['payload']

/** The state after each event: `fold(events)[i]` belongs to `events[i]`. */
export function fold(events: readonly FormEvent[]): Step[] {
  const bySeq = new Map<number, Step>()
  const steps: Step[] = []
  let cur: Step = { data: {}, pageNo: 0 }
  for (const e of events) {
    switch (e.type) {
      case 'started':
        cur = { data: structuredClone(e.payload.data), pageNo: e.payload.pageNo }
        break
      case 'value_changed': {
        const data = { ...cur.data }
        if (isEmpty(e.payload.value)) delete data[e.payload.name]
        else data[e.payload.name] = structuredClone(e.payload.value)
        cur = { ...cur, data }
        break
      }
      case 'page_changed':
        cur = { ...cur, pageNo: e.payload.pageNo }
        break
      case 'jumped':
        // A jump to an unknown or later seq keeps the state, so a damaged log still replays.
        cur = bySeq.get(e.payload.toSeq) ?? cur
        break
      case 'completed':
      case 'opened':
      case 'closed':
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
export function nextEvent<T extends FormEventType>(
  events: readonly FormEvent[],
  type: T,
  payload: PayloadOf<T>,
  now: Date = new Date(),
): FormEvent {
  const seq = events.length ? events[events.length - 1].seq + 1 : 0
  return { seq, at: now.toISOString(), type, payload } as FormEvent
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

/** A short, readable answer for the history panel. */
export function formatValue(value: unknown, max = 40): string {
  let text: string
  if (value === undefined || value === null || value === '') text = 'cleared'
  else if (typeof value === 'boolean') text = value ? 'Yes' : 'No'
  else if (Array.isArray(value)) text = value.map((v) => formatValue(v, Infinity)).join(', ')
  else if (typeof value === 'object') text = JSON.stringify(value)
  else text = String(value)
  return text.length > max ? `${text.slice(0, max - 3)}...` : text
}

/** The codes of the browsers in a log, in order of appearance. */
export function browserCodes(events: readonly FormEvent[]): string[] {
  return [...new Set(events.flatMap((e) => e.visitor || []))]
}

/**
 * A short label and detail for one event, or undefined for events a person need not
 * see: `jumped` (the history graph draws it) and derived answers.
 */
export function describeEvent(e: FormEvent): { label: string; detail: string } | undefined {
  switch (e.type) {
    case 'started':
      return { label: 'Start', detail: '' }
    case 'value_changed':
      // Expression results change with every answer they read; listing them is noise.
      if (e.payload.derived) return undefined
      return { label: e.payload.title || e.payload.name, detail: formatValue(e.payload.value) }
    case 'page_changed':
      return { label: `Page ${e.payload.pageNo + 1}`, detail: '' }
    case 'jumped':
      return undefined
    case 'completed':
      return { label: 'Completed', detail: '' }
    case 'opened':
      return { label: 'Opened', detail: '' }
    case 'closed':
      return { label: 'Closed', detail: '' }
  }
}
