import { fold, type FormEvent } from './form-events'
import { mergeEvents } from './merge-events'

const at = (s: number) => new Date(Date.UTC(2026, 0, 1, 0, 0, s)).toISOString()
const start: FormEvent = {
  seq: 0,
  at: at(0),
  type: 'started',
  payload: { data: { a: 0 }, pageNo: 0, formHash: 'x' },
}
const set = (seq: number, name: string, value: unknown, s = seq): FormEvent => ({
  seq,
  at: at(s),
  type: 'value_changed',
  payload: { name, value },
})
const theirs = (e: FormEvent): FormEvent => ({ ...e, visitor: 'other', mine: false })

describe('mergeEvents', () => {
  it('appends what others stored when nothing waits here', () => {
    const m = mergeEvents([start], 0, [theirs(set(1, 'b', 1))])
    expect(m.events.map((e) => e.seq)).toEqual([0, 1])
    expect(m).toMatchObject({ pending: [], storedThrough: 1, changed: true })
  })

  it('moves unsent events behind the stored ones, so no answer is lost and the later one wins', () => {
    const mine = [set(1, 'a', 'mine', 11), set(2, 'c', 3, 12)]
    const m = mergeEvents([start, ...mine], 0, [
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
    const jump = (seq: number, toSeq: number): FormEvent => ({
      seq,
      at: at(20 + seq),
      type: 'jumped',
      payload: { toSeq },
    })
    const local = [start, set(1, 'a', 1, 11), set(2, 'a', 2, 12), jump(3, 1), jump(4, 0)]
    const m = mergeEvents(local, 0, [theirs(set(1, 'b', 9))])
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
    } as FormEvent
    const m = mergeEvents(local, 0, [stored])
    expect(m).toMatchObject({ changed: false, storedThrough: 1 })
    expect(m.pending).toEqual([local[2]])
    expect(m.events.map((e) => e.seq)).toEqual([0, 1, 2])
  })

  it('turns a second start into opened, so it does not reset the answers', () => {
    const m = mergeEvents([{ ...start, at: at(9) }], -1, [theirs(start), theirs(set(1, 'b', 1))])
    expect(m.pending).toEqual([{ seq: 2, at: at(9), type: 'opened', payload: {} }])
    expect(fold(m.events).at(-1)!.data).toEqual({ a: 0, b: 1 })
  })
})
