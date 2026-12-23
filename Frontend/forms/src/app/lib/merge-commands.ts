import { canonicalJson, type RespondentCommand } from './respondent-commands'

export interface MergedLog {
  /** The stored log, then this browser's unsent events with new seqs. */
  events: RespondentCommand[]
  /** The unsent events alone. */
  pending: RespondentCommand[]
  /** The highest stored seq. */
  storedThrough: number
  /** The new seq of each local event that was renumbered. */
  seqs: Map<number, number>
  /** False when the server only returned this browser's own events, so nothing changed. */
  changed: boolean
}

/**
 * Puts `incoming`, the stored events after `storedThrough`, into the local log. Two browsers
 * on one form number their events alike; the server keeps the first and refuses the second,
 * which moves its unsent events behind the stored ones here and sends them again.
 * An answer sent later wins, as if both people had taken turns.
 */
export function mergeCommands(
  events: readonly RespondentCommand[],
  storedThrough: number,
  incoming: readonly RespondentCommand[],
): MergedLog {
  const stored = events.filter((e) => e.seq <= storedThrough)
  const unsent = events.filter((e) => e.seq > storedThrough)
  const last = incoming.at(-1)?.seq ?? storedThrough

  // A lost response or a beacon: the server has some of the unsent events already.
  const arrived = new Map(incoming.map((e) => [key(e), e.seq]))
  const seqs = new Map<number, number>()
  const pending: RespondentCommand[] = []
  for (const e of unsent) {
    const seq = arrived.get(key(e))
    if (seq !== undefined) {
      if (seq !== e.seq) seqs.set(e.seq, seq)
      continue
    }
    const next = { ...e, seq: last + 1 + pending.length }
    if (next.seq !== e.seq) seqs.set(e.seq, next.seq)
    pending.push(next)
  }
  const known = new Set(unsent.map(key))
  return {
    events: [...stored, ...incoming, ...pending.map((e) => retarget(e, seqs))],
    pending: pending.map((e) => retarget(e, seqs)),
    storedThrough: last,
    seqs,
    changed: seqs.size > 0 || incoming.some((e) => !known.has(key(e))),
  }
}

function retarget(e: RespondentCommand, seqs: Map<number, number>): RespondentCommand {
  if (e.command === 'JumpTo') {
    const toSeq = seqs.get(e.payload.toSeq)
    return toSeq === undefined ? e : { ...e, payload: { toSeq } }
  }
  // Two people opened an empty form together. A second `StartForm` would reset the answers.
  if (e.command === 'StartForm' && e.seq > 0)
    return { seq: e.seq, at: e.at, command: 'OpenForm', payload: {} }
  return e
}

/** The same event, whatever its seq. The server may write the time with fewer digits. */
function key(e: RespondentCommand): string {
  return `${e.command} ${Date.parse(e.at)} ${canonicalJson(e.payload)}`
}
