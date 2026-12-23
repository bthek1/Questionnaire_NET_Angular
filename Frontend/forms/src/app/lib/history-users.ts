import type { RespondentCommand } from './respondent-commands'

export interface HistoryUser {
  /** "You", or "User 2" for the second browser in the log. */
  label: string
  mine: boolean
  /** Tailwind classes. The label always stands next to the colour, so colour is never alone. */
  fill: string
  stroke: string
  background: string
}

// Whole class names, so Tailwind finds them. The first user keeps the colour of the timeline.
const COLORS = [
  {
    fill: 'fill-[var(--color-primary)]',
    stroke: 'stroke-[var(--color-primary)]',
    background: 'bg-[var(--color-primary)]',
  },
  { fill: 'fill-orange-600', stroke: 'stroke-orange-600', background: 'bg-orange-600' },
  { fill: 'fill-emerald-600', stroke: 'stroke-emerald-600', background: 'bg-emerald-600' },
  { fill: 'fill-fuchsia-600', stroke: 'stroke-fuchsia-600', background: 'bg-fuchsia-600' },
  { fill: 'fill-sky-500', stroke: 'stroke-sky-500', background: 'bg-sky-500' },
  { fill: 'fill-yellow-600', stroke: 'stroke-yellow-600', background: 'bg-yellow-600' },
]
const UNKNOWN = { fill: 'fill-gray-500', stroke: 'stroke-gray-500', background: 'bg-gray-500' }

/** An event recorded in this page has no `mine` yet: the server sets it. */
function isMine(e: RespondentCommand): boolean {
  return e.mine ?? e.visitor === undefined
}

/**
 * Who made each event, by seq, numbered by first appearance: everyone who opens the form
 * sees the same numbers and colours. A user is a browser, so one person with two devices is two.
 */
export function historyUsers(events: readonly RespondentCommand[]): Map<number, HistoryUser> {
  const users = new Map<string, HistoryUser>()
  const bySeq = new Map<number, HistoryUser>()
  let count = 0
  for (const e of events) {
    const mine = isMine(e)
    const key = mine ? 'me' : (e.visitor ?? '')
    let user = users.get(key)
    if (!user) {
      // Events from before signatures were stored have no browser.
      user = key
        ? { label: mine ? 'You' : `User ${count + 1}`, mine, ...COLORS[count++ % COLORS.length] }
        : { label: 'Unknown user', mine, ...UNKNOWN }
      users.set(key, user)
    }
    bySeq.set(e.seq, user)
  }
  return bySeq
}
