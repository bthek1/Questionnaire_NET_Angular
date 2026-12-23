import { TestBed } from '@angular/core/testing'
import { ReplayPage } from './replay.page'
import { fold, formHash, type RespondentCommand } from '@/lib/respondent-commands'
import { makeInstance, makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'
import type { Form } from '@/types'

const liveJson = makeType().formJson
const snapshot = { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'old' }] }] }

const t0 = Date.parse('2026-01-01T09:00:00Z')
const at = (ms: number) => new Date(t0 + ms).toISOString()

function log(json: object = liveJson): RespondentCommand[] {
  return [
    {
      seq: 0,
      at: at(0),
      command: 'StartForm',
      payload: { data: {}, pageNo: 0, formHash: formHash(json) },
    },
    {
      seq: 1,
      at: at(1000),
      command: 'ChangeAnswer',
      payload: { name: 'mood', value: 3, title: 'Mood' },
    },
    {
      seq: 2,
      at: at(1000),
      command: 'ChangeAnswer',
      payload: { name: 'calc', value: 6, derived: true },
    },
    // A 4 s gap: playback caps it at 2 s.
    {
      seq: 3,
      at: at(5000),
      command: 'ChangeAnswer',
      payload: { name: 'mood', value: 5, title: 'Mood' },
    },
    { seq: 4, at: at(5500), command: 'JumpTo', payload: { toSeq: 1 } },
  ]
}

async function setup(
  q: Form | number = makeInstance({ startedAt: at(0) }),
  events: RespondentCommand[] | number = log(),
) {
  const page = await renderPage(ReplayPage, { id: 'q1' })
  await page.respond('GET', '/forms/q1', q)
  if (typeof q !== 'number') await page.respond('GET', '/forms/q1/commands', events)
  const el = page.fixture.nativeElement as HTMLElement
  const position = () => el.querySelector('[data-testid="replay-position"]')?.textContent ?? ''
  const restored = () => page.survey()!.restore.mock.calls.at(-1)?.[0]
  const click = async (label: string) => {
    page.button(label)[0].click()
    await page.settle()
  }
  /** Clicks without waiting on timers, for tests that fake them. */
  const press = (label: string) => {
    page.button(label)[0].click()
    TestBed.tick()
  }
  return { ...page, el, position, restored, click, press }
}

describe('ReplayPage', () => {
  afterEach(() => vi.useRealTimers())

  it('shows not found when the form fetch fails', async () => {
    const { text } = await setup(404)
    expect(text()).toContain('Form not found.')
  })

  it('explains an empty log', async () => {
    const { text, survey } = await setup(makeInstance(), [])
    expect(text()).toContain('No recorded interactions for this form yet.')
    expect(survey()).toBeUndefined()
  })

  it('reports a log that fails to load', async () => {
    const { text } = await setup(makeInstance(), 500)
    expect(text()).toContain('The recorded interactions could not be loaded.')
  })

  it('renders the live form read-only before submit and starts at the first event', async () => {
    const { survey, position, restored, text } = await setup()
    expect(text()).toContain('Replay: Mood Check - Run')
    expect(text()).toContain('In progress')
    expect(survey()!.surveyJson()).toEqual(liveJson)
    expect(survey()!.readOnly()).toBe(true)
    expect(position()).toContain('#0 of 4')
    expect(restored()).toEqual({ data: {}, pageNo: 0 })
  })

  it('shows which browser sent each event', async () => {
    const codes = ['7f3a9c21', '7f3a9c21', '7f3a9c21', '00c0ffee', null]
    const { el, click } = await setup(
      undefined,
      log().map((e, i) => ({ ...e, visitor: codes[i], mine: false })),
    )
    const browser = () =>
      el.querySelector('[data-testid="replay-browser"]')!.textContent!.replace(/\s+/g, ' ').trim()
    expect(browser()).toBe('2 browsers sent these events. This one: User 1, 7f3a9c21')
    await click('End')
    expect(browser()).toBe('2 browsers sent these events. This one: Not recorded')
    await click('Back')
    expect(browser()).toBe('2 browsers sent these events. This one: User 2, 00c0ffee')
  })

  it('names a single browser, and says when an old log has none', async () => {
    const one = await setup(
      undefined,
      log().map((e) => ({ ...e, visitor: '7f3a9c21' })),
    )
    expect(one.text()).toContain('Browser: 7f3a9c21')
    TestBed.resetTestingModule()
    const old = await setup()
    expect(old.text()).toContain('Browser: Not recorded')
  })

  it('renders the submitted snapshot after submit', async () => {
    const { survey, text } = await setup(
      makeInstance({ submittedAt: at(6000), surveyJsonSnapshot: snapshot }),
      log(snapshot),
    )
    expect(survey()!.surveyJson()).toEqual(snapshot)
    expect(text()).toContain('Submitted')
    expect(text()).not.toContain('The form changed')
  })

  it('warns when the form changed after the respondent started', async () => {
    const { el } = await setup(
      makeInstance({ submittedAt: at(6000), surveyJsonSnapshot: snapshot }),
    )
    expect(el.querySelector('[data-testid="replay-form-changed"]')).not.toBeNull()
  })

  it('steps forward, back, to the end and to the start, restoring each step', async () => {
    const { click, position, restored, survey } = await setup()
    const steps = fold(log())

    await click('Forward')
    expect(position()).toContain('#1 of 4')
    expect(restored()).toEqual(steps[1])
    expect(survey()!.reveal).toHaveBeenLastCalledWith('mood')

    await click('End')
    expect(position()).toContain('#4 of 4')
    expect(restored()).toEqual(steps[1])

    await click('Back')
    expect(restored()).toEqual(steps[3])

    await click('Start')
    expect(position()).toContain('#0 of 4')
    expect(restored()).toEqual(steps[0])
  })

  it('does not scroll to derived values', async () => {
    const { click, survey } = await setup()
    await click('End')
    await click('Back')
    await click('Back')
    expect(survey()!.reveal).not.toHaveBeenCalledWith('calc')
  })

  it('seeks with the scrubber and with a click in the panel', async () => {
    const { el, settle, position } = await setup()
    const range = el.querySelector<HTMLInputElement>('input[type="range"]')!
    range.value = '3'
    range.dispatchEvent(new Event('input'))
    await settle()
    expect(position()).toContain('#3 of 4')

    // Rows are the current timeline, without the derived #2 and the jump #4: #1, #0.
    // #3, left behind by the jump back to #1, is a past point. The one shown is disabled.
    const rows = el.querySelectorAll<HTMLButtonElement>('[data-testid="history-row"]')
    const point = el.querySelector<HTMLButtonElement>('[data-testid="history-point"]')!
    expect(rows).toHaveLength(2)
    expect(point.title).toContain('#3')
    expect(point.disabled).toBe(true)
    rows[0].click()
    await settle()
    expect(position()).toContain('#1 of 4')
    expect(rows[0].getAttribute('aria-current')).toBe('step')
    expect(point.disabled).toBe(false)

    // On the jump itself, the row whose state is shown is highlighted.
    range.value = '4'
    range.dispatchEvent(new Event('input'))
    await settle()
    expect(rows[0].getAttribute('aria-current')).toBe('step')
  })

  it('plays with the real gaps, capped at 2 s and divided by the speed', async () => {
    const { press, position } = await setup()
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })
    const tick = (ms: number) => {
      vi.advanceTimersByTime(ms)
      TestBed.tick()
    }

    press('Play')
    tick(999)
    expect(position()).toContain('#0 of 4')
    tick(1)
    expect(position()).toContain('#1 of 4')
    tick(0)
    expect(position()).toContain('#2 of 4')
    // 4 s apart, capped at 2 s.
    tick(1999)
    expect(position()).toContain('#2 of 4')
    tick(1)
    expect(position()).toContain('#3 of 4')
  })

  it('plays faster at a higher speed, stops at the end, and Play restarts', async () => {
    const { press, position, button } = await setup()
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })
    press('16x')
    expect(button('16x')[0].getAttribute('aria-pressed')).toBe('true')
    press('Play')
    for (let i = 0; i < 6; i++) {
      vi.advanceTimersByTime(125)
      TestBed.tick()
    }
    expect(position()).toContain('#4 of 4')
    expect(button('Play')).toHaveLength(1)

    press('Play')
    expect(position()).toContain('#0 of 4')
    press('Pause')
    vi.advanceTimersByTime(5000)
    TestBed.tick()
    expect(position()).toContain('#0 of 4')
  })
})
