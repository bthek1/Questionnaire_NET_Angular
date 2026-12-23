import type { RespondentCommand } from './respondent-commands'
import { historyGraph, historyPath } from './history-graph'

let seq = 0
const at = '2026-12-10T00:00:00.000Z'
const start = (): RespondentCommand => ({
  seq: seq++,
  at,
  command: 'StartForm',
  payload: { data: {}, pageNo: 0, formHash: '0' },
})
const set = (name: string, derived?: boolean): RespondentCommand => ({
  seq: seq++,
  at,
  command: 'ChangeAnswer',
  payload: { name, value: 1, ...(derived ? { derived } : {}) },
})
const jump = (toSeq: number): RespondentCommand => ({
  seq: seq++,
  at,
  command: 'JumpTo',
  payload: { toSeq },
})

const shown = (e: RespondentCommand) =>
  e.command !== 'JumpTo' && !(e.command === 'ChangeAnswer' && e.payload.derived)
const summary = (events: RespondentCommand[]) =>
  historyGraph(events, shown).rows.map((r) => [r.event.seq, r.lane, r.current])

beforeEach(() => (seq = 0))

describe('historyGraph', () => {
  it('puts a log without jumps on one line, newest first', () => {
    const g = historyGraph([start(), set('a'), set('b')], shown)
    expect(g.lanes).toBe(1)
    expect(g.rows.map((r) => [r.event.seq, r.lane, r.current, r.into, r.down])).toEqual([
      [2, 0, true, [], true],
      [1, 0, true, [0], true],
      [0, 0, true, [0], false],
    ])
  })

  it('moves what a jump left behind to a side lane that forks from the target', () => {
    // 0 start, 1 a, 2 b, 3 c, 4 back to 1, 5 d: b and c are overwritten.
    const events = [start(), set('a'), set('b'), set('c'), jump(1), set('d')]
    const g = historyGraph(events, shown)
    expect(g.lanes).toBe(2)
    expect(summary(events)).toEqual([
      [5, 0, true],
      [3, 1, false],
      [2, 1, false],
      [1, 0, true],
      [0, 0, true],
    ])
    const [d, c, b, a] = g.rows
    expect(d.into).toEqual([])
    expect(c.through).toEqual([0])
    expect(b.through).toEqual([0])
    // Both lanes meet at the jump target.
    expect(a.into).toEqual([0, 1])
  })

  it('gives each abandoned branch its own lane while they overlap, and reuses free lanes', () => {
    // 0 start, 1 a, 2 b, 3 back to 1, 4 c, 5 back to 0, 6 d.
    const events = [start(), set('a'), set('b'), jump(1), set('c'), jump(0), set('d')]
    expect(summary(events)).toEqual([
      [6, 0, true],
      [4, 1, false],
      [2, 2, false],
      [1, 1, false],
      [0, 0, true],
    ])
    expect(historyGraph(events, shown).lanes).toBe(3)
  })

  it('reuses a side lane once its branch has joined the main line', () => {
    // 0 start, 1 a, 2 b, 3 back to 1, 4 c, 5 d, 6 back to 4, 7 e: b and d are overwritten.
    const events = [start(), set('a'), set('b'), jump(1), set('c'), set('d'), jump(4), set('e')]
    expect(summary(events)).toEqual([
      [7, 0, true],
      [5, 1, false],
      [4, 0, true],
      [2, 1, false],
      [1, 0, true],
      [0, 0, true],
    ])
    expect(historyGraph(events, shown).lanes).toBe(2)
  })

  it('puts an overwritten point back on the main line when a jump returns to it', () => {
    // 0 start, 1 a, 2 b, 3 back to 1, 4 c, 5 back to 2, 6 d: c is now the overwritten one.
    const events = [start(), set('a'), set('b'), jump(1), set('c'), jump(2), set('d')]
    expect(summary(events)).toEqual([
      [6, 0, true],
      [4, 1, false],
      [2, 0, true],
      [1, 0, true],
      [0, 0, true],
    ])
    const rows = historyGraph(events, shown).rows
    expect(rows[2].through).toEqual([1])
    expect(rows[3].into).toEqual([0, 1])
  })

  it('links hidden events through to the nearest shown one', () => {
    const events = [start(), set('x', true), set('a'), jump(0), set('x', true), set('b')]
    const g = historyGraph(events, shown)
    expect(summary(events)).toEqual([
      [5, 0, true],
      [2, 1, false],
      [0, 0, true],
    ])
    expect(g.shownSeq.get(4)).toBe(0)
    expect(g.shownSeq.get(3)).toBe(0)
    expect(g.shownSeq.get(1)).toBe(0)
    expect(g.shownSeq.get(2)).toBe(2)
    // Each row's parent skips the hidden events between them.
    expect(g.rows.map((r) => [r.event.seq, r.parent])).toEqual([
      [5, 0],
      [2, 0],
      [0, undefined],
    ])
  })

  it('treats a jump to an unknown or later seq as a plain step, as fold does', () => {
    const events = [start(), set('a'), jump(9), set('b')]
    expect(summary(events)).toEqual([
      [3, 0, true],
      [1, 0, true],
      [0, 0, true],
    ])
  })

  it('handles an empty log', () => {
    expect(historyGraph([], shown)).toEqual({ rows: [], lanes: 1, shownSeq: new Map() })
  })
})

describe('historyPath', () => {
  // 0 start, 1 a, 2 b, 3 c, 4 jump to 1, 5 d
  const log = () => {
    seq = 0
    return [start(), set('a'), set('b'), set('c'), jump(1), set('d')]
  }
  const path = (from: number, to: number) =>
    historyPath(log(), from, to).map((s) => `${s.back ? '<' : '>'}${s.index}`)

  it('rewinds along the current timeline without the two ends', () => {
    expect(path(5, 1)).toEqual(['<4'])
    expect(path(5, 0)).toEqual(['<4', '<1'])
  })

  it('goes back to where the branches meet, then forward onto the overwritten branch', () => {
    expect(path(5, 3)).toEqual(['<4', '<1', '>2'])
  })

  it('fast-forwards from an overwritten point to the latest', () => {
    expect(path(3, 5)).toEqual(['<2', '<1', '>4'])
    expect(path(0, 5)).toEqual(['>1', '>4'])
  })

  it('is empty between neighbours and for the same point', () => {
    expect(path(2, 3)).toEqual([])
    expect(path(3, 3)).toEqual([])
  })
})
