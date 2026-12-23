import { TestBed } from '@angular/core/testing'
import type { RespondentCommand } from '@/lib/respondent-commands'
import { EditHistoryPanel } from './edit-history-panel'

const at = '2026-12-10T09:00:00.000Z'
// 0 start, 1 name, 2 mood good, 3 mood bad, 4 back to 2, 5 an expression, 6 notes:
// "bad" is overwritten, and #4 and #5 get no row.
const events: RespondentCommand[] = [
  { seq: 0, at, command: 'StartForm', payload: { data: {}, pageNo: 0, formHash: '0' } },
  {
    seq: 1,
    at,
    command: 'ChangeAnswer',
    payload: { name: 'name', value: 'Ada', title: 'Your name' },
  },
  { seq: 2, at, command: 'ChangeAnswer', payload: { name: 'mood', value: 'good', title: 'Mood' } },
  { seq: 3, at, command: 'ChangeAnswer', payload: { name: 'mood', value: 'bad', title: 'Mood' } },
  { seq: 4, at, command: 'JumpTo', payload: { toSeq: 2 } },
  { seq: 5, at, command: 'ChangeAnswer', payload: { name: 'x', value: 1, derived: true } },
  {
    seq: 6,
    at,
    command: 'ChangeAnswer',
    payload: { name: 'notes', value: 'Fine', title: 'Notes' },
  },
]

function render(inputs: Record<string, unknown> = {}) {
  const fixture = TestBed.createComponent(EditHistoryPanel)
  fixture.componentRef.setInput('events', events)
  for (const [key, value] of Object.entries(inputs)) fixture.componentRef.setInput(key, value)
  fixture.detectChanges()
  const el = fixture.nativeElement as HTMLElement
  const rows = () => {
    fixture.detectChanges()
    return [...el.querySelectorAll<HTMLButtonElement>('[data-testid="history-row"]')]
  }
  const row = (seq: number) => rows().find((r) => r.textContent!.includes(`#${seq}`))!
  const paths = () => {
    fixture.detectChanges()
    return [...el.querySelectorAll('svg path')].map((p) => ({
      d: p.getAttribute('d'),
      dashed: p.getAttribute('class')!.includes('stroke-dasharray'),
    }))
  }
  const points = () => {
    fixture.detectChanges()
    return [...el.querySelectorAll<HTMLButtonElement>('[data-testid="history-point"]')]
  }
  const jumps: number[] = []
  fixture.componentInstance.jump.subscribe((seq) => jumps.push(seq))
  return { fixture, el, rows, row, paths, points, jumps }
}

describe('EditHistoryPanel', () => {
  it('lists the current timeline newest first, with text, and no jumps or expression results', () => {
    const { rows, el } = render()
    const text = rows().map((r) => r.textContent!.replace(/\s+/g, ' ').trim())
    expect(text.map((t) => t.match(/#(\d+)/)![1])).toEqual(['6', '2', '1', '0'])
    expect(text[0]).toMatch(/#6\s*Notes\s*Fine/)
    expect(text[1]).toMatch(/#2\s*Mood\s*good/)
    expect(el.textContent).not.toContain('Back to')
    expect(el.textContent).toContain('4 edits')
  })

  it('shows a past timeline as dots without text, named only by tooltip', () => {
    const { points } = render()
    expect(points()).toHaveLength(1)
    const bad = points()[0]
    expect(bad.hasAttribute('data-overwritten')).toBe(true)
    expect(bad.title).toBe(`#3 Mood: bad, ${new Date(at).toLocaleTimeString()} (overwritten)`)
    // Only screen readers get the text.
    expect(bad.querySelector('.sr-only')!.textContent).toBe(bad.title)
    expect(bad.textContent!.trim()).toBe(bad.title)
  })

  it('draws the current timeline on the right and the past one dashed on its left', () => {
    const { el, points, paths } = render()
    const svg = el.querySelector('svg')!
    // Two lanes of 20 px; four rows of 40 px.
    expect(svg.getAttribute('width')).toBe('40')
    expect(svg.getAttribute('height')).toBe('160')
    const main = [...svg.querySelectorAll('circle')].filter((c) => c.getAttribute('r') !== '8')
    expect(main.map((c) => [c.getAttribute('cx'), c.getAttribute('cy')])).toEqual([
      ['30', '20'],
      ['30', '60'],
      ['30', '100'],
      ['30', '140'],
    ])
    // The past point sits a full row above the point it was replaced at (#2), over row #6.
    expect(points()[0].style.left).toBe('10px')
    expect(points()[0].style.top).toBe('20px')
    expect(paths()).toEqual([
      { d: 'M30 20V140', dashed: false },
      { d: 'M30 60C30 20 10 60 10 20', dashed: true },
    ])
  })

  it('extends a long past timeline above the newest row, one full row per point', () => {
    const { fixture, el, rows, points, paths } = render()
    // Going back a long way: 0 start, 1 a, 2 b, 3 c, 4 d, 5 back to 1, 6 e.
    // The past timeline b, c, d is taller than the one row (e) above its fork (a).
    const v = (seq: number, name: string) =>
      ({
        seq,
        at,
        command: 'ChangeAnswer',
        payload: { name, value: 1, title: name },
      }) as RespondentCommand
    fixture.componentRef.setInput('events', [
      events[0],
      v(1, 'a'),
      v(2, 'b'),
      v(3, 'c'),
      v(4, 'd'),
      { seq: 5, at, command: 'JumpTo', payload: { toSeq: 1 } },
      v(6, 'e'),
    ])
    const tops = points().map((p) => [p.title.slice(0, 2), p.style.top])
    expect(tops).toEqual([
      ['#2', '100px'],
      ['#3', '60px'],
      ['#4', '20px'],
    ])
    // The rows stay one apart: e at 100, a at 140, start at 180, with room above e for d.
    expect(rows()).toHaveLength(3)
    expect((el.querySelector('ol') as HTMLElement).style.paddingTop).toBe('80px')
    expect(el.querySelector('svg')!.getAttribute('height')).toBe('200')
    expect(paths()).toEqual([
      { d: 'M30 100V180', dashed: false },
      { d: 'M30 140C30 100 10 140 10 100', dashed: true },
      { d: 'M10 100V20', dashed: true },
    ])
  })

  it('gives past timelines that would overlap their own lanes', () => {
    const { fixture, points } = render()
    const v = (seq: number, name: string) =>
      ({
        seq,
        at,
        command: 'ChangeAnswer',
        payload: { name, value: 1, title: name },
      }) as RespondentCommand
    // 0 start, 1 a, 2 b, 3 c, 4 back to 1, 5 d, 6 e, 7 back to 5, 8 f:
    // b, c fork from a; e forks from d, higher up, at the same height as c.
    fixture.componentRef.setInput('events', [
      events[0],
      v(1, 'a'),
      v(2, 'b'),
      v(3, 'c'),
      { seq: 4, at, command: 'JumpTo', payload: { toSeq: 1 } },
      v(5, 'd'),
      v(6, 'e'),
      { seq: 7, at, command: 'JumpTo', payload: { toSeq: 5 } },
      v(8, 'f'),
    ])
    const left = Object.fromEntries(points().map((p) => [p.title.slice(0, 2), p.style.left]))
    expect(left).toEqual({ '#2': '30px', '#3': '30px', '#6': '10px' })
  })

  it('draws a log without jumps as one line', () => {
    const { fixture, el, points } = render()
    fixture.componentRef.setInput('events', events.slice(0, 3))
    fixture.detectChanges()
    expect(el.querySelector('svg')!.getAttribute('width')).toBe('20')
    expect(points()).toHaveLength(0)
  })

  it('highlights the newest row by default and disables only the one being shown', () => {
    const { rows, points } = render()
    expect(rows()[0].getAttribute('aria-current')).toBe('step')
    expect(rows().map((r) => r.disabled)).toEqual([true, false, false, false])
    expect(points()[0].disabled).toBe(false)
  })

  it('draws one ring that moves to the point being shown', () => {
    const { fixture, el, points } = render()
    const rings = () => {
      fixture.detectChanges()
      return [...el.querySelectorAll<SVGCircleElement>('svg circle[r="8"]')]
    }
    const first = rings()[0].style.transform
    fixture.componentRef.setInput('current', 3)
    expect(rings()).toHaveLength(1)
    expect(rings()[0].style.transform).not.toBe(first)
    expect(rings()[0].style.transform).toBe(
      `translate(${points()[0].style.left}, ${points()[0].style.top})`,
    )
  })

  it('highlights the row or point whose state a hidden current event shows', () => {
    const { fixture, row, points } = render({ current: 4 })
    expect(row(2).getAttribute('aria-current')).toBe('step')
    fixture.componentRef.setInput('current', 5)
    expect(row(2).getAttribute('aria-current')).toBe('step')
    fixture.componentRef.setInput('current', 3)
    expect(points()[0].getAttribute('aria-current')).toBe('step')
    expect(points()[0].disabled).toBe(true)
    expect(row(6).disabled).toBe(false)
  })

  it('emits the seq of a clicked row or past point', () => {
    const { row, points, jumps } = render()
    points()[0].click()
    row(1).click()
    expect(jumps).toEqual([3, 1])
  })

  it('disables every row and point when not interactive', () => {
    const { rows, points, jumps } = render({ interactive: false })
    expect([...rows(), ...points()].every((r) => r.disabled)).toBe(true)
    rows()[2].click()
    points()[0].click()
    expect(jumps).toEqual([])
  })

  it('shows a hint until the first answer', () => {
    const { fixture, el, rows } = render()
    fixture.componentRef.setInput('events', events.slice(0, 1))
    expect(rows()).toHaveLength(1)
    expect(el.textContent).toContain('Your answers will appear here')
    expect(el.textContent).toContain('0 edits')
  })

  it('shows no names while one person filled in the form', () => {
    const { el } = render({ events: events.map((e) => ({ ...e, visitor: 'a', mine: false })) })
    expect(el.querySelector('[data-testid="history-users"]')).toBeNull()
    expect(el.querySelector('[data-testid="history-user"]')).toBeNull()
  })

  it('shows who made each change when there are several people', () => {
    // #2 and #3 came from another browser; #3 is overwritten.
    const shared = events.map((e) => {
      const mine = e.seq !== 2 && e.seq !== 3
      return { ...e, visitor: mine ? 'a' : 'b', mine }
    })
    const { el, rows, row, points } = render({ events: shared })
    const clean = (e: Element) => e.textContent!.replace(/\s+/g, ' ').trim()
    const legend = el.querySelector('[data-testid="history-users"]')!
    expect([...legend.querySelectorAll('li')].map(clean)).toEqual(['You', 'User 2'])
    const name = (r: Element) => clean(r.querySelector('[data-testid="history-user"]')!)
    expect(rows().map(name)).toEqual(['You', 'User 2', 'You', 'You'])
    expect(name(row(2))).toBe('User 2')
    expect(points()[0].title).toContain('#3 Mood: bad by User 2')
    const dots = [...el.querySelectorAll('svg circle')].map((c) => c.getAttribute('class')!)
    expect(dots[1]).toContain('fill-orange-600')
    expect(dots[2]).toContain('fill-[var(--color-primary)]')
  })
})
