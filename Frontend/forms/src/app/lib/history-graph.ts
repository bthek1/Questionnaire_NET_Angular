import type { RespondentCommand } from './respondent-commands'

export interface GraphRow {
  event: RespondentCommand
  /** The column of the node. Lane 0 is the path to the latest event. */
  lane: number
  /** False when a later jump back left this event behind. */
  current: boolean
  /** Lanes whose line comes from the row above into the node. */
  into: number[]
  /** A line leaves the node downward, in its own lane, towards its parent. */
  down: boolean
  /** Lanes whose line passes the row without touching the node. */
  through: number[]
  /** The seq of the nearest shown ancestor, if any. */
  parent?: number
}

export interface HistoryGraph {
  /** Newest first. */
  rows: GraphRow[]
  /** The number of lanes the widest row needs. */
  lanes: number
  /** For every seq, the seq of the row that shows its state: itself or its nearest shown ancestor. */
  shownSeq: Map<number, number>
}

/**
 * The index of each event's parent: the event before it, except a `JumpTo`, whose parent is
 * its target. Every chain of parents ends at index 0.
 */
export function parentIndexes(events: readonly RespondentCommand[]): (number | undefined)[] {
  const indexOf = new Map(events.map((e, i) => [e.seq, i]))
  return events.map((e, i) => {
    if (e.command === 'JumpTo') {
      const to = indexOf.get(e.payload.toSeq)
      // An unknown or later target keeps the state, as in fold.
      if (to !== undefined && to < i) return to
    }
    return i > 0 ? i - 1 : undefined
  })
}

/** One event passed on the way between two points of the log. */
export interface PathStep {
  index: number
  /** Towards the start (rewind), as opposed to away from it (fast-forward). */
  back: boolean
}

/**
 * The events passed between event `from` and event `to`, both by index, without the two ends:
 * back along the parents to where the two branches meet, then forward to `to`.
 */
export function historyPath(
  events: readonly RespondentCommand[],
  from: number,
  to: number,
): PathStep[] {
  const parent = parentIndexes(events)
  const up = (i: number) => {
    const chain: number[] = []
    for (let k: number | undefined = i; k !== undefined; k = parent[k]) chain.push(k)
    return chain
  }
  const fromUp = up(from)
  const toUp = up(to)
  const onFrom = new Set(fromUp)
  const meet = toUp.find((k) => onFrom.has(k))!
  const back = fromUp.slice(1, fromUp.indexOf(meet) + 1).filter((k) => k !== to)
  const forward = toUp.slice(1, toUp.indexOf(meet)).reverse()
  return [
    ...back.map((index) => ({ index, back: true })),
    ...forward.map((index) => ({ index, back: false })),
  ]
}

/**
 * The log as a `git log --graph`, newest first. An event's parent is the event before it,
 * except a `JumpTo`, whose parent is its target: going back starts a new branch there.
 * Lane 0 holds the path to the latest event, and what a jump left behind sits in side lanes.
 * Events for which `shown` is false get no row and only link their neighbours.
 */
export function historyGraph(
  events: readonly RespondentCommand[],
  shown: (e: RespondentCommand) => boolean,
): HistoryGraph {
  const parent = parentIndexes(events)
  const isShown = events.map(shown)
  const shownAncestor = (i: number | undefined) => {
    while (i !== undefined && !isShown[i]) i = parent[i]
    return i
  }
  const onPath = new Set<number>()
  for (let i: number | undefined = events.length - 1; i !== undefined && i >= 0; i = parent[i]) {
    onPath.add(i)
  }

  // lanes[k] is the index of the node that lane k leads down to.
  const lanes: (number | undefined)[] = []
  const rows: GraphRow[] = []
  let width = 1
  for (let i = events.length - 1; i >= 0; i--) {
    if (!isShown[i]) continue
    const into = lanes.flatMap((w, k) => (w === i ? [k] : []))
    const through = lanes.flatMap((w, k) => (w !== undefined && w !== i ? [k] : []))
    let lane = onPath.has(i) ? 0 : into[0]
    if (lane === undefined) {
      lane = lanes.findIndex((w, k) => k > 0 && w === undefined)
      if (lane < 0) lane = Math.max(lanes.length, 1)
    }
    for (const k of into) lanes[k] = undefined
    const next = shownAncestor(parent[i])
    lanes[lane] = next
    width = Math.max(width, lanes.length, lane + 1)
    while (lanes.length && lanes.at(-1) === undefined) lanes.pop()
    rows.push({
      event: events[i],
      lane,
      current: onPath.has(i),
      into,
      down: next !== undefined,
      through,
      parent: next === undefined ? undefined : events[next].seq,
    })
  }

  const shownSeq = new Map<number, number>()
  events.forEach((e, i) => {
    const at = shownAncestor(i)
    if (at !== undefined) shownSeq.set(e.seq, events[at].seq)
  })
  return { rows, lanes: width, shownSeq }
}
