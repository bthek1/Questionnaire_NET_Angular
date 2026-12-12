import fixtures from '../../../../testdata/form-events.json'
import {
  browserCodes,
  describeEvent,
  diffAnswers,
  fold,
  formHash,
  formatValue,
  nextEvent,
  type FormEvent,
  type Step,
} from './form-events'

const cases = fixtures as unknown as { name: string; events: FormEvent[]; steps: Step[] }[]

describe('browserCodes', () => {
  const event = (seq: number, visitor?: string | null): FormEvent => ({
    seq,
    at: '2026-01-01T00:00:00Z',
    type: 'opened',
    payload: {},
    visitor,
  })

  it('lists each browser once, in order, and skips events without a code', () => {
    const log = [event(0), event(1, 'b'), event(2, 'a'), event(3, null), event(4, 'b')]
    expect(browserCodes(log)).toEqual(['b', 'a'])
    expect(browserCodes([event(0, null)])).toEqual([])
  })
})

describe('fold', () => {
  it.each(cases.map((c) => [c.name, c] as const))('%s', (_, c) => {
    expect(fold(c.events)).toEqual(c.steps)
  })

  it('returns no steps for an empty log', () => {
    expect(fold([])).toEqual([])
  })

  it('does not share state with the events it reads', () => {
    const events: FormEvent[] = [
      {
        seq: 0,
        at: '',
        type: 'started',
        payload: { data: { a: { b: 1 } }, pageNo: 0, formHash: '' },
      },
      { seq: 1, at: '', type: 'value_changed', payload: { name: 'l', value: [1] } },
    ]
    const [first, second] = fold(events)
    ;(first.data['a'] as { b: number }).b = 2
    ;(second.data['l'] as number[]).push(2)
    expect(events[0].payload).toEqual({ data: { a: { b: 1 } }, pageNo: 0, formHash: '' })
    expect(events[1].payload).toEqual({ name: 'l', value: [1] })
  })
})

describe('nextEvent', () => {
  const now = new Date('2026-02-03T04:05:06Z')

  it('starts at seq 0', () => {
    expect(nextEvent([], 'page_changed', { pageNo: 1 }, now)).toEqual({
      seq: 0,
      at: '2026-02-03T04:05:06.000Z',
      type: 'page_changed',
      payload: { pageNo: 1 },
    })
  })

  it('follows the last seq, even after a gap', () => {
    const events = cases[4].events
    expect(nextEvent(events, 'completed', {}, now).seq).toBe(7)
  })
})

describe('diffAnswers', () => {
  it('lists changed, added and removed answers, ignoring key order', () => {
    expect(
      diffAnswers({ a: 1, b: { x: 1, y: 2 }, c: 3 }, { a: 2, b: { y: 2, x: 1 }, d: 4 }),
    ).toEqual([{ name: 'a', value: 2 }, { name: 'c' }, { name: 'd', value: 4 }])
  })

  it('is empty when nothing differs', () => {
    expect(diffAnswers({ a: [1] }, { a: [1] })).toEqual([])
  })
})

describe('formHash', () => {
  it('ignores key order and undefined values', () => {
    expect(formHash({ a: 1, b: [{ x: 1, y: 2 }] })).toBe(
      formHash({ b: [{ y: 2, x: 1, z: undefined }], a: 1 }),
    )
  })

  it('changes when a value changes', () => {
    expect(formHash({ a: 1 })).not.toBe(formHash({ a: 2 }))
    expect(formHash([1, 2])).not.toBe(formHash([2, 1]))
  })

  it('is 8 hex characters for any JSON value', () => {
    for (const v of [null, undefined, 'text', 3, true, {}])
      expect(formHash(v)).toMatch(/^[0-9a-f]{8}$/)
  })
})

describe('formatValue', () => {
  it.each([
    [undefined, 'cleared'],
    [null, 'cleared'],
    ['', 'cleared'],
    [true, 'Yes'],
    [false, 'No'],
    [7, '7'],
    [['a', 'b', true], 'a, b, Yes'],
    [{ row: 'col' }, '{"row":"col"}'],
  ])('formats %j as %s', (value, text) => {
    expect(formatValue(value)).toBe(text)
  })

  it('shortens long text', () => {
    expect(formatValue('x'.repeat(50), 10)).toBe('xxxxxxx...')
  })
})

describe('describeEvent', () => {
  const at = '2026-01-01T00:00:00Z'

  it('labels each visible event type', () => {
    const events: FormEvent[] = [
      { seq: 0, at, type: 'started', payload: { data: {}, pageNo: 0, formHash: 'h' } },
      { seq: 1, at, type: 'value_changed', payload: { name: 'q1', title: 'Mood', value: true } },
      { seq: 2, at, type: 'value_changed', payload: { name: 'q2', value: ['a', 'b'] } },
      { seq: 3, at, type: 'page_changed', payload: { pageNo: 1 } },
      { seq: 4, at, type: 'completed', payload: {} },
      { seq: 5, at, type: 'opened', payload: {} },
      { seq: 6, at, type: 'closed', payload: {} },
    ]
    expect(events.map(describeEvent)).toEqual([
      { label: 'Start', detail: '' },
      { label: 'Mood', detail: 'Yes' },
      { label: 'q2', detail: 'a, b' },
      { label: 'Page 2', detail: '' },
      { label: 'Completed', detail: '' },
      { label: 'Opened again', detail: '' },
      { label: 'Closed', detail: '' },
    ])
  })

  it('hides jumps and derived answers', () => {
    expect(describeEvent({ seq: 0, at, type: 'jumped', payload: { toSeq: 0 } })).toBeUndefined()
    const derived: FormEvent = {
      seq: 1,
      at,
      type: 'value_changed',
      payload: { name: 'score', value: 3, derived: true },
    }
    expect(describeEvent(derived)).toBeUndefined()
  })
})
