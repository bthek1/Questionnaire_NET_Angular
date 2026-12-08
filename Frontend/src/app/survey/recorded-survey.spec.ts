import { provideHttpClient, withInterceptors } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { By } from '@angular/platform-browser'
import type { Model } from 'survey-core'
import { apiInterceptor } from '@/api/http'
import { fold, formHash, type FormEvent } from '@/lib/form-events'
import { RecordedSurvey } from './recorded-survey'
import { SurveyRenderer } from './survey-renderer'

beforeAll(() => {
  globalThis.ResizeObserver ??= class {
    observe = vi.fn()
    unobserve = vi.fn()
    disconnect = vi.fn()
  }
})

const json = {
  pages: [
    {
      name: 'p1',
      elements: [
        { type: 'text', name: 'name', title: 'Your name', defaultValue: 'Anon' },
        { type: 'text', name: 'age', inputType: 'number', title: 'Age' },
        { type: 'expression', name: 'double', expression: '{age} * 2' },
        { type: 'checkbox', name: 'tags', choices: ['a', 'b', 'c'] },
      ],
    },
    {
      name: 'p2',
      elements: [
        { type: 'boolean', name: 'ok', title: 'OK?' },
        { type: 'radiogroup', name: 'pick', choices: ['x', 'y'] },
      ],
    },
  ],
}

const TOKEN = 'tok'
const EVENTS_URL = `/api/forms/by-token/${TOKEN}/events`

interface Options {
  /** With a token the log is stored: answer its GET with these events or an error status. */
  stored?: FormEvent[] | number
}

async function setup(surveyJson: object = json, { stored }: Options = {}) {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(withInterceptors([apiInterceptor])), provideHttpClientTesting()],
  })
  const http = TestBed.inject(HttpTestingController)
  const fixture = TestBed.createComponent(RecordedSurvey)
  fixture.componentRef.setInput('surveyJson', surveyJson)
  if (stored !== undefined) fixture.componentRef.setInput('shareToken', TOKEN)
  const settle = async () => {
    for (let i = 0; i < 3; i++) {
      await new Promise((resolve) => setTimeout(resolve))
      TestBed.tick()
    }
  }
  fixture.detectChanges()
  await settle()
  if (typeof stored === 'number') {
    http.expectOne(EVENTS_URL).flush({ detail: 'error' }, { status: stored, statusText: 'Error' })
  } else if (stored) {
    http.expectOne(EVENTS_URL).flush(stored)
  }
  await settle()

  const completed: object[] = []
  fixture.componentInstance.complete.subscribe((d) => completed.push(d))
  const renderer = () =>
    fixture.debugElement.query(By.directive(SurveyRenderer)).componentInstance as SurveyRenderer
  const model = () => (renderer() as unknown as { model: () => Model }).model()
  const el = fixture.nativeElement as HTMLElement
  const rows = () => {
    TestBed.tick()
    return [...el.querySelectorAll<HTMLButtonElement>('[data-testid="history-row"]')]
  }
  const log = () => fixture.componentInstance.log()
  const last = () => fold(log()).at(-1)!
  const jump = (seq: number) =>
    (fixture.componentInstance as unknown as { jumpTo(seq: number): void }).jumpTo(seq)
  /** Answers the pending append and returns the seqs it carried. */
  const appended = async (status = 204) => {
    await settle()
    const req = http.expectOne({ method: 'POST', url: EVENTS_URL })
    const seqs = (req.request.body as { events: FormEvent[] }).events.map((e) => e.seq)
    if (status === 204) req.flush(null, { status: 204, statusText: 'No Content' })
    else req.flush({ detail: 'error' }, { status, statusText: 'Error' })
    await settle()
    return seqs
  }
  return { fixture, http, settle, model, el, rows, log, last, jump, completed, appended }
}

describe('RecordedSurvey', () => {
  it('starts the log with the defaults, the page and the form hash', async () => {
    const { log, rows } = await setup()
    expect(log()).toEqual([
      expect.objectContaining({
        seq: 0,
        type: 'started',
        payload: { data: { name: 'Anon', double: 0 }, pageNo: 0, formHash: formHash(json) },
      }),
    ])
    expect(rows().map((r) => r.textContent)).toEqual([expect.stringContaining('Start')])
  })

  it('shows each answer as a row with its title and value, newest first', async () => {
    const { model, rows, el } = await setup()
    expect(el.textContent).toContain('Your answers will appear here')
    model().setValue('age', 4)
    model().setValue('tags', ['a', 'c'])

    const text = rows().map((r) => r.textContent!.replace(/\s+/g, ' '))
    expect(text).toHaveLength(3)
    // #1 is the expression result, logged before the answer and not listed.
    expect(text[0]).toMatch(/tags\s*a, c/)
    expect(text[1]).toMatch(/#2\s*Age\s*4/)
    expect(text[2]).toContain('Start')
    expect(el.textContent).toContain('2 edits')
    expect(rows()[0].getAttribute('aria-current')).toBe('step')
  })

  it('does not let the latest row be clicked, so it never logs a no-op jump', async () => {
    const { model, rows, log } = await setup()
    model().setValue('age', 4)
    const before = log().length

    expect(rows()[0].disabled).toBe(true)
    expect(rows()[1].disabled).toBe(false)
    rows()[0].click()
    expect(log()).toHaveLength(before)
  })

  it('records expression results but does not list them', async () => {
    const { model, log, rows } = await setup()
    model().setValue('age', 4)
    expect(log().map((e) => e.type === 'value_changed' && e.payload.name)).toContain('double')
    expect(rows()).toHaveLength(2)
  })

  it('moves the survey back when a row is clicked, and logs the jump', async () => {
    const { model, rows, log } = await setup()
    model().setValue('age', 4)
    model().nextPage()
    model().setValue('ok', true)

    // Newest first: ok, Page 2, Age, Start.
    rows()[2].click()

    expect(model().data).toEqual({ name: 'Anon', age: 4, double: 8 })
    expect(model().currentPageNo).toBe(0)
    expect(log().at(-1)).toEqual(expect.objectContaining({ type: 'jumped', payload: { toSeq: 2 } }))
    expect(rows()[0].textContent).toContain('Back to #2')
    expect(rows()[0].getAttribute('aria-current')).toBe('step')
  })

  it('logs page changes', async () => {
    const { model, log, rows } = await setup()
    model().nextPage()
    expect(log().at(-1)).toEqual(
      expect.objectContaining({ type: 'page_changed', payload: { pageNo: 1 } }),
    )
    expect(rows()[0].textContent).toContain('Page 2')
  })

  it('logs completed, then emits the answers', async () => {
    const { model, log, completed, settle } = await setup()
    model().setValue('age', 2)
    model().doComplete()
    await settle()
    expect(log().at(-1)!.type).toBe('completed')
    expect(completed).toEqual([{ name: 'Anon', age: 2, double: 4 }])
  })

  it('restores the last step when the model is rebuilt under an existing log', async () => {
    const { fixture, model, log } = await setup()
    model().setValue('age', 5)
    fixture.componentRef.setInput('surveyJson', { ...json, title: 'Rebuilt' })
    fixture.detectChanges()
    TestBed.tick()
    expect(model().data).toEqual({ name: 'Anon', age: 5, double: 10 })
    expect(log().filter((e) => e.type === 'started')).toHaveLength(1)
    // A rebuild in the same page load is not a new open.
    expect(log().some((e) => e.type === 'opened')).toBe(false)
  })

  it('logs what an expression recomputes to after a jump', async () => {
    const { model, log, last, jump } = await setup()
    model().setValue('age', 30)
    // The expression result (#1) is logged before age (#2), so the state after #1 has
    // double = 60 without age. Restoring it makes SurveyJS recompute double to 0.
    jump(1)
    expect(model().data).toEqual({ name: 'Anon', double: 0 })
    expect(last().data).toEqual(model().data)
    expect(log().at(-1)).toEqual(
      expect.objectContaining({
        type: 'value_changed',
        payload: { name: 'double', value: 0, derived: true },
      }),
    )
  })

  it('opens the history from the phone button and closes it after a jump', async () => {
    const { el, rows, model } = await setup()
    model().setValue('age', 1)
    TestBed.tick()
    const panel = () => el.querySelector('[data-testid="history-panel"]')!
    expect(panel().classList).toContain('hidden')

    const open = [...el.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('History ('),
    )!
    expect(open.textContent).toContain('History (1)')
    open.click()
    TestBed.tick()
    expect(panel().classList).not.toContain('hidden')

    rows().at(-1)!.click()
    TestBed.tick()
    expect(panel().classList).toContain('hidden')
  })

  describe('with a share token', () => {
    afterEach(() => {
      vi.useRealTimers()
      vi.unstubAllGlobals()
      delete (document as unknown as Record<string, unknown>)['visibilityState']
    })

    it('stores the log and resumes it after a reload', async () => {
      const first = await setup(json, { stored: [] })
      first.model().setValue('age', 4)
      first.model().nextPage()
      first.model().setValue('ok', true)
      void first.fixture.componentInstance.flush()
      expect(await first.appended()).toEqual([0, 1, 2, 3, 4])
      const log = first.log()

      TestBed.resetTestingModule()
      const second = await setup(json, { stored: log })
      expect(second.log().slice(0, -1)).toEqual(log)
      expect(second.log().at(-1)).toEqual(expect.objectContaining({ seq: 5, type: 'opened' }))
      expect(second.model().data).toEqual({ name: 'Anon', age: 4, double: 8, ok: true })
      expect(second.model().currentPageNo).toBe(1)
      expect(second.rows()[0].textContent).toContain('Opened again')

      // New events continue the stored seqs.
      second.model().setValue('pick', 'x')
      void second.fixture.componentInstance.flush()
      expect(await second.appended()).toEqual([5, 6])
    })

    it('sends the log before it emits the answers', async () => {
      const { model, completed, appended, settle } = await setup(json, { stored: [] })
      model().doComplete()
      await settle()
      expect(completed).toEqual([])
      expect(await appended()).toEqual([0, 1])
      expect(completed).toEqual([{ name: 'Anon', double: 0 }])
    })

    it('resends a batch that failed', async () => {
      const { model, fixture, appended } = await setup(json, { stored: [] })
      void fixture.componentInstance.flush()
      expect(await appended(500)).toEqual([0])
      model().setValue('age', 1)
      void fixture.componentInstance.flush()
      expect(await appended()).toEqual([0, 1, 2])
    })

    it('keeps the log local when the stored log fails to load', async () => {
      const { model, fixture, http, log } = await setup(json, { stored: 500 })
      model().setValue('age', 1)
      expect(await fixture.componentInstance.flush()).toBe(true)
      http.expectNone({ method: 'POST', url: EVENTS_URL })
      expect(log().map((e) => e.type)).toEqual(['started', 'value_changed', 'value_changed'])
    })

    it('flushes every 3 seconds', async () => {
      vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
      const { appended } = await setup(json, { stored: [] })
      vi.advanceTimersByTime(3000)
      expect(await appended()).toEqual([0])
    })

    it('beacons the queue when the page is hidden and when it is destroyed', async () => {
      const fetch = vi.fn(() => Promise.resolve(new Response(null, { status: 204 })))
      vi.stubGlobal('fetch', fetch)
      const { fixture } = await setup(json, { stored: [] })

      Object.defineProperty(document, 'visibilityState', { value: 'hidden', configurable: true })
      document.dispatchEvent(new Event('visibilitychange'))
      expect(fetch).toHaveBeenCalledWith(
        EVENTS_URL,
        expect.objectContaining({ method: 'POST', keepalive: true }),
      )
      const body = JSON.parse(
        (fetch.mock.calls[0] as unknown as [string, RequestInit])[1].body as string,
      )
      expect(body.events.map((e: FormEvent) => e.seq)).toEqual([0])

      fixture.destroy()
      expect(fetch).toHaveBeenCalledTimes(2)
      const last = JSON.parse(
        (fetch.mock.calls[1] as unknown as [string, RequestInit])[1].body as string,
      ) as { events: FormEvent[] }
      expect(last.events.map((e) => [e.seq, e.type])).toEqual([
        [0, 'started'],
        [1, 'closed'],
      ])
    })

    it('records closed on page hide, opened on a back/forward cache restore, once each', async () => {
      const fetch = vi.fn(() => Promise.resolve(new Response(null, { status: 204 })))
      vi.stubGlobal('fetch', fetch)
      const { log } = await setup(json, { stored: [] })
      const types = () => log().map((e) => e.type)

      window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }))
      window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }))
      expect(types()).toEqual(['started', 'closed'])
      expect(fetch).toHaveBeenCalledTimes(2)

      window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: false }))
      expect(types()).toEqual(['started', 'closed'])
      window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }))
      window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }))
      expect(types()).toEqual(['started', 'closed', 'opened'])
    })

    it('does not record closed after completed', async () => {
      vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response(null, { status: 204 }))))
      const { model, fixture, log, appended, settle } = await setup(json, { stored: [] })
      model().doComplete()
      await settle()
      await appended()
      fixture.destroy()
      expect(log().map((e) => e.type)).toEqual(['started', 'completed'])
    })
  })

  it('keeps fold(log) equal to the model through random edits, page moves and jumps', async () => {
    const values: Record<string, unknown[]> = {
      name: ['Ada', 'Bo', '', undefined],
      age: [1, 7, 30, undefined],
      tags: [['a'], ['b', 'c'], [], undefined],
      ok: [true, false, undefined],
      pick: ['x', 'y', undefined],
    }
    const names = Object.keys(values)

    for (const seed of [1, 2, 3, 4, 5]) {
      TestBed.resetTestingModule()
      const { model, log, last, jump } = await setup()
      const random = mulberry32(seed)
      const pickOne = <T>(xs: readonly T[]) => xs[Math.floor(random() * xs.length)]

      for (let i = 0; i < 60; i++) {
        const op = random()
        if (op < 0.6) {
          const name = pickOne(names)
          model().setValue(name, structuredClone(pickOne(values[name])))
        } else if (op < 0.8) {
          if (model().currentPageNo === 0) model().nextPage()
          else model().prevPage()
        } else {
          jump(pickOne(log()).seq)
        }
        const step = last()
        expect({ seed, i, data: step.data, pageNo: step.pageNo }).toEqual({
          seed,
          i,
          data: model().data,
          pageNo: model().currentPageNo,
        })
      }
    }
    // 300 steps on a real SurveyJS model take several seconds in jsdom.
  }, 30_000)
})

/** A small seeded PRNG, so a failing sequence can be replayed from its seed. */
function mulberry32(seed: number) {
  let a = seed
  return () => {
    a = (a + 0x6d2b79f5) | 0
    let t = Math.imul(a ^ (a >>> 15), 1 | a)
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296
  }
}
