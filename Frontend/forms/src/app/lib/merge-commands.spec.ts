import { fold, type RespondentCommand } from './respondent-commands'
import { mergeCommands } from './merge-commands'

const at = (s: number) => new Date(Date.UTC(2026, 0, 1, 0, 0, s)).toISOString()
const start: RespondentCommand = {
  seq: 0,
  at: at(0),
  command: 'StartForm',
  payload: { data: { a: 0 }, pageNo: 0, formHash: 'x' },
}
const set = (seq: number, name: string, value: unknown, s = seq): RespondentCommand => ({
  seq,
  at: at(s),
  command: 'ChangeAnswer',
  payload: { name, value },
})
const theirs = (e: RespondentCommand): RespondentCommand => ({
  ...e,
  visitor: 'other',
  mine: false,
})

describe('mergeCommands', () => {
  it('appends what others stored when nothing waits here', () => {
    const m = mergeCommands([start], 0, [theirs(set(1, 'b', 1))])
    expect(m.events.map((e) => e.seq)).toEqual([0, 1])
    expect(m).toMatchObject({ pending: [], storedThrough: 1, changed: true })
  })

  it('moves unsent events behind the stored ones, so no answer is lost and the later one wins', () => {
    const mine = [set(1, 'a', 'mine', 11), set(2, 'c', 3, 12)]
    const m = mergeCommands([start, ...mine], 0, [
      theirs(set(1, 'a', 'theirs')),
      theirs(set(2, 'b', 2)),
    ])
    expect(m.pending.map((e) => e.seq)).toEqual([3, 4])
    expect([...m.seqs]).toEqual([
      [1, 3],
      [2, 4],
    ])
    expect(fold(m.events).at(-1)!.data).toEqual({ a: 'mine', b: 2, c: 3 })
  })

  it('moves the target of an unsent jump with the event it points at', () => {
    const jump = (seq: number, toSeq: number): RespondentCommand => ({
      seq,
      at: at(20 + seq),
      command: 'JumpTo',
      payload: { toSeq },
    })
    const local = [start, set(1, 'a', 1, 11), set(2, 'a', 2, 12), jump(3, 1), jump(4, 0)]
    const m = mergeCommands(local, 0, [theirs(set(1, 'b', 9))])
    expect(m.pending.map((e) => [e.seq, e.payload])).toEqual([
      [2, { name: 'a', value: 1 }],
      [3, { name: 'a', value: 2 }],
      [4, { toSeq: 2 }],
      [5, { toSeq: 0 }],
    ])
  })

  it('recognises its own events after a lost response, whatever the time format or key order', () => {
    const local = [start, set(1, 'a', { x: 1, y: 2 }), set(2, 'b', 2)]
    const stored = {
      ...set(1, 'a', { y: 2, x: 1 }),
      at: '2026-01-01T00:00:01Z',
      mine: true,
    } as RespondentCommand
    const m = mergeCommands(local, 0, [stored])
    expect(m).toMatchObject({ changed: false, storedThrough: 1 })
    expect(m.pending).toEqual([local[2]])
    expect(m.events.map((e) => e.seq)).toEqual([0, 1, 2])
  })

  it('turns a second start into opened, so it does not reset the answers', () => {
    const m = mergeCommands([{ ...start, at: at(9) }], -1, [theirs(start), theirs(set(1, 'b', 1))])
    expect(m.pending).toEqual([{ seq: 2, at: at(9), command: 'OpenForm', payload: {} }])
    expect(fold(m.events).at(-1)!.data).toEqual({ a: 0, b: 1 })
  })
})
