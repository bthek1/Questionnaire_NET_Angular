import { provideHttpClient, withInterceptors } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { By } from '@angular/platform-browser'
import type { Model } from 'survey-core'
import { of } from 'rxjs'
import { apiInterceptor } from '@/api/http'
import { fold, formHash, type RespondentCommand } from '@/lib/respondent-commands'
import {
  SURVEY_TRANSPORT,
  browserTransport,
  type PageEvents,
  type SurveyTransport,
} from '@/lib/survey-transport'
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
const COMMANDS_URL = `/api/tenants/org/forms/by-token/${TOKEN}/commands`

interface Options {
  /** With a token the log is stored: answer its GET with these events or an error status. */
  stored?: RespondentCommand[] | number
  /** Replaces the browser's EventSource and keepalive fetch, as the mobile app does. */
  transport?: SurveyTransport
}

async function setup(surveyJson: object = json, { stored, transport }: Options = {}) {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(withInterceptors([apiInterceptor])),
      provideHttpClientTesting(),
      transport ? { provide: SURVEY_TRANSPORT, useValue: transport } : [],
    ],
  })
  const http = TestBed.inject(HttpTestingController)
  const fixture = TestBed.createComponent(RecordedSurvey)
  fixture.componentRef.setInput('surveyJson', surveyJson)
  if (stored !== undefined) fixture.componentRef.setInput('link', { tenant: 'org', token: TOKEN })
  const settle = async () => {
    for (let i = 0; i < 3; i++) {
      await new Promise((resolve) => setTimeout(resolve))
      TestBed.tick()
    }
  }
  fixture.detectChanges()
  await settle()
  if (typeof stored === 'number') {
    http.expectOne(COMMANDS_URL).flush({ detail: 'error' }, { status: stored, statusText: 'Error' })
  } else if (stored) {
    http.expectOne(COMMANDS_URL).flush(stored)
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
  /** The dots of past timelines, which have no row. */
  const points = () => {
    TestBed.tick()
    return [...el.querySelectorAll<HTMLButtonElement>('[data-testid="history-point"]')]
  }
  const log = () => fixture.componentInstance.log()
  const last = () => fold(log()).at(-1)!
  const jump = (seq: number) =>
    (fixture.componentInstance as unknown as { jumpTo(seq: number): void }).jumpTo(seq)
  /** Answers the pending append and returns the seqs it carried. */
  const appended = async (status = 204) => {
    await settle()
    const req = http.expectOne({ method: 'POST', url: COMMANDS_URL })
    const seqs = (req.request.body as { commands: RespondentCommand[] }).commands.map((e) => e.seq)
    if (status === 204) req.flush(null, { status: 204, statusText: 'No Content' })
    else {
      req.flush({ detail: 'error' }, { status, statusText: 'Error' })
      await settle()
      // A refused send asks what others stored. Here: nothing.
      http.expectOne((r) => r.method === 'GET' && r.url === COMMANDS_URL).flush([])
    }
    await settle()
    return seqs
  }
  return { fixture, http, settle, model, el, rows, points, log, last, jump, completed, appended }
}

describe('RecordedSurvey', () => {
  it('starts the log with the defaults, the page and the form hash', async () => {
    const { log, rows } = await setup()
    expect(log()).toEqual([
      expect.objectContaining({
        seq: 0,
        command: 'StartForm',
        payload: { data: { name: 'Anon', double: 0 }, pageNo: 0, formHash: formHash(json) },
      }),
    ])
    expect(rows().map((r) => r.textContent)).toEqual([expect.stringContaining('Start')])
  })

  it('tells the respondent that changes are recorded', async () => {
    const { el } = await setup()
    expect(el.querySelector('app-recording-notice')!.textContent).toContain('is recorded')
  })

  it('shows each answer as a row with its title and value, newest first', async () => {
    const { model, rows, el } = await setup()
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
    expect(log().map((e) => e.command === 'ChangeAnswer' && e.payload.name)).toContain('double')
    expect(rows()).toHaveLength(2)
  })

  it('shows an earlier point when a row is clicked, and logs nothing', async () => {
    const { model, rows, log, el } = await setup()
    model().setValue('age', 4)
    model().nextPage()
    model().setValue('ok', true)
    const before = log().length

    // Newest first: ok, Page 2, Age, Start.
    rows()[2].click()

    expect(model().data).toEqual({ name: 'Anon', age: 4, double: 8 })
    expect(model().currentPageNo).toBe(0)
    expect(log()).toHaveLength(before)
    expect(rows()).toHaveLength(4)
    expect(rows()[2].getAttribute('aria-current')).toBe('step')
    expect(rows()[2].disabled).toBe(true)
    expect(rows()[0].disabled).toBe(false)
    expect(el.querySelector('[data-testid="history-viewing"]')!.textContent).toContain(
      'Viewing #2 (Age: 4)',
    )
  })

  it('logs the jump when an answer changes after looking back', async () => {
    const { model, rows, points, log, last } = await setup()
    model().setValue('age', 4)
    model().setValue('tags', ['a'])
    rows()[1].click()
    model().setValue('tags', ['b'])

    expect(log().slice(-2)).toEqual([
      expect.objectContaining({ command: 'JumpTo', payload: { toSeq: 2 } }),
      expect.objectContaining({
        command: 'ChangeAnswer',
        payload: expect.objectContaining({ name: 'tags', value: ['b'] }),
      }),
    ])
    expect(last().data).toEqual(model().data)
    // The jump is the branch in the graph, not a row: tags = a is a past point, without a row.
    expect(rows().map((r) => r.textContent)).not.toContain(expect.stringContaining('Back to'))
    expect(rows()).toHaveLength(3)
    expect(points().map((p) => p.title)).toEqual([
      expect.stringMatching(/^#3 tags: a,.*\(overwritten\)$/),
    ])
    expect(rows()[0].getAttribute('aria-current')).toBe('step')
  })

  it('returns to the latest point from the newest row or the button, and logs nothing', async () => {
    const { model, rows, log, el } = await setup()
    model().setValue('age', 4)
    model().nextPage()
    model().setValue('ok', true)
    const before = log().length
    const banner = () => {
      TestBed.tick()
      return el.querySelector<HTMLElement>('[data-testid="history-viewing"]')
    }

    rows()[3].click()
    expect(model().data).toEqual({ name: 'Anon', double: 0 })
    rows()[0].click()
    expect(model().data).toEqual({ name: 'Anon', age: 4, double: 8, ok: true })
    expect(model().currentPageNo).toBe(1)
    expect(banner()).toBeNull()

    rows()[2].click()
    TestBed.tick()
    banner()!.querySelector('button')!.click()
    TestBed.tick()
    expect(model().data).toEqual({ name: 'Anon', age: 4, double: 8, ok: true })
    expect(banner()).toBeNull()
    expect(log()).toHaveLength(before)
  })

  describe('with motion allowed', () => {
    beforeEach(() => {
      vi.stubGlobal('matchMedia', () => ({ matches: true }))
    })
    afterEach(() => {
      vi.useRealTimers()
      vi.unstubAllGlobals()
    })

    it('rewinds through each answer to the point clicked, then fast-forwards back', async () => {
      const { model, rows, log, el } = await setup()
      model().setValue('age', 4)
      model().setValue('name', 'Ada')
      model().setValue('tags', ['a'])
      const before = log().length
      vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })
      const banner = () => {
        TestBed.tick()
        return el.querySelector('[data-testid="history-travel"]')?.textContent?.trim()
      }

      // Newest first: tags, name, age, Start. From tags back to Start passes name and age.
      rows()[3].click()
      expect(model().data).toEqual({ name: 'Ada', age: 4, double: 8 })
      expect(banner()).toMatch(/^Rewinding\s+to #0, at #3$/)
      expect(rows()[1].getAttribute('aria-current')).toBe('step')
      expect(el.querySelector('app-survey-renderer')!.hasAttribute('inert')).toBe(true)
      vi.advanceTimersToNextTimer()
      expect(model().data).toEqual({ name: 'Anon', age: 4, double: 8 })
      expect(rows()[2].getAttribute('aria-current')).toBe('step')
      vi.advanceTimersToNextTimer()
      expect(model().data).toEqual({ name: 'Anon', double: 0 })
      expect(banner()).toBeUndefined()
      expect(el.querySelector('[data-testid="history-viewing"]')!.textContent).toContain('#0')
      expect(el.querySelector('app-survey-renderer')!.hasAttribute('inert')).toBe(false)

      rows()[0].click()
      expect(model().data).toEqual({ name: 'Anon', age: 4, double: 8 })
      expect(banner()).toMatch(/^Fast-forwarding\s+to the latest, at #2$/)
      vi.runAllTimers()
      expect(model().data).toEqual({ name: 'Ada', age: 4, double: 8, tags: ['a'] })
      expect(banner()).toBeUndefined()
      expect(log()).toHaveLength(before)
    })

    it('starts a new jump from the frame on screen', async () => {
      const { model, rows, log } = await setup()
      model().setValue('age', 4)
      model().setValue('name', 'Ada')
      model().setValue('tags', ['a'])
      const before = log().length
      vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })

      rows()[3].click()
      // Mid-rewind, on name = Ada: the newest row goes straight back.
      rows()[0].click()
      vi.runAllTimers()
      expect(model().data).toEqual({ name: 'Ada', age: 4, double: 8, tags: ['a'] })
      expect(rows()[0].getAttribute('aria-current')).toBe('step')
      expect(log()).toHaveLength(before)
    })
  })

  it('logs the page moved to while looking back, once an answer changes', async () => {
    const { model, rows, log, last } = await setup()
    model().setValue('age', 4)
    model().setValue('name', 'Ada')
    rows()[1].click()
    model().nextPage()
    expect(log().at(-1)!.command).toBe('ChangeAnswer')
    model().setValue('ok', true)

    expect(
      log()
        .slice(-3)
        .map((e) => e.command),
    ).toEqual(['JumpTo', 'ChangePage', 'ChangeAnswer'])
    expect(last()).toEqual({ data: model().data, pageNo: 1 })
  })

  it('logs the jump before completed when the survey is completed while looking back', async () => {
    const { model, rows, log, last, completed, settle } = await setup()
    model().setValue('age', 4)
    model().setValue('name', 'Ada')
    rows()[1].click()
    model().doComplete()
    await settle()

    expect(
      log()
        .slice(-2)
        .map((e) => e.command),
    ).toEqual(['JumpTo', 'CompleteForm'])
    expect(last().data).toEqual({ name: 'Anon', age: 4, double: 8 })
    expect(completed).toEqual([last().data])
  })

  it('logs no page change when the respondent comes back to the page they were looking at', async () => {
    const { model, rows, log, last } = await setup()
    model().setValue('age', 4)
    model().setValue('name', 'Ada')
    rows()[1].click()
    model().nextPage()
    model().prevPage()
    model().setValue('name', 'Bo')

    expect(
      log()
        .slice(-2)
        .map((e) => e.command),
    ).toEqual(['JumpTo', 'ChangeAnswer'])
    expect(last()).toEqual({ data: model().data, pageNo: 0 })
  })

  it('stops looking back when the model is rebuilt, and shows the latest point', async () => {
    const { fixture, model, rows, log, el } = await setup()
    model().setValue('age', 4)
    model().setValue('name', 'Ada')
    rows()[1].click()
    const before = log().length

    fixture.componentRef.setInput('surveyJson', { ...json, title: 'Rebuilt' })
    fixture.detectChanges()
    TestBed.tick()
    expect(el.querySelector('[data-testid="history-viewing"]')).toBeNull()
    expect(model().data).toEqual({ name: 'Ada', age: 4, double: 8 })
    expect(log()).toHaveLength(before)
  })

  it('continues from an overwritten point, which then rejoins the main line', async () => {
    const { model, rows, points, last } = await setup()
    model().setValue('age', 4)
    model().setValue('name', 'Ada')
    rows()[1].click()
    model().setValue('name', 'Bo')
    // Rows: Bo, Age, Start. Ada is a past point.
    expect(points().map((p) => p.title)).toEqual([expect.stringContaining('Ada')])

    points()[0].click()
    expect(model().data).toEqual({ name: 'Ada', age: 4, double: 8 })
    model().setValue('tags', ['a'])
    expect(last().data).toEqual(model().data)
    // Bo is the overwritten one now, and Ada is back on the main line.
    expect(points().map((p) => p.title)).toEqual([expect.stringContaining('Bo')])
    expect(rows().map((r) => r.textContent)).toContainEqual(expect.stringContaining('Ada'))
  })

  it('logs page changes', async () => {
    const { model, log, rows } = await setup()
    model().nextPage()
    expect(log().at(-1)).toEqual(
      expect.objectContaining({ command: 'ChangePage', payload: { pageNo: 1 } }),
    )
    expect(rows()[0].textContent).toContain('Page 2')
  })

  it('logs completed, then emits the answers', async () => {
    const { model, log, completed, settle } = await setup()
    model().setValue('age', 2)
    model().doComplete()
    await settle()
    expect(log().at(-1)!.command).toBe('CompleteForm')
    expect(completed).toEqual([{ name: 'Anon', age: 2, double: 4 }])
  })

  it('restores the last step when the model is rebuilt under an existing log', async () => {
    const { fixture, model, log } = await setup()
    model().setValue('age', 5)
    fixture.componentRef.setInput('surveyJson', { ...json, title: 'Rebuilt' })
    fixture.detectChanges()
    TestBed.tick()
    expect(model().data).toEqual({ name: 'Anon', age: 5, double: 10 })
    expect(log().filter((e) => e.command === 'StartForm')).toHaveLength(1)
    // A rebuild in the same page load is not a new open.
    expect(log().some((e) => e.command === 'OpenForm')).toBe(false)
  })

  it('logs what an expression recomputed to after a jump, once the jump is logged', async () => {
    const { model, log, last, jump } = await setup()
    model().setValue('age', 30)
    model().setValue('name', 'Ada')
    // The expression result (#1) is logged before age (#2), so the state after #1 has
    // double = 60 without age. Restoring it makes SurveyJS recompute double to 0.
    jump(1)
    expect(model().data).toEqual({ name: 'Anon', double: 0 })
    model().setValue('name', 'Bo')
    expect(last().data).toEqual(model().data)
    expect(log().slice(-3)).toEqual([
      expect.objectContaining({ command: 'JumpTo', payload: { toSeq: 1 } }),
      expect.objectContaining({
        command: 'ChangeAnswer',
        payload: { name: 'double', value: 0, derived: true },
      }),
      expect.objectContaining({
        command: 'ChangeAnswer',
        payload: expect.objectContaining({ name: 'name' }),
      }),
    ])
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
      expect(second.log().at(-1)).toEqual(expect.objectContaining({ seq: 5, command: 'OpenForm' }))
      expect(second.model().data).toEqual({ name: 'Anon', age: 4, double: 8, ok: true })
      expect(second.model().currentPageNo).toBe(1)
      expect(second.rows()[0].textContent).toContain('Opened')

      // New events continue the stored seqs.
      second.model().setValue('pick', 'x')
      void second.fixture.componentInstance.flush()
      expect(await second.appended()).toEqual([5, 6])
    })

    it('logs the new result when the owner changed an expression since the last visit', async () => {
      const first = await setup(json, { stored: [] })
      first.model().setValue('age', 4)
      const log = first.log()

      TestBed.resetTestingModule()
      const tripled = JSON.parse(JSON.stringify(json).replace('{age} * 2', '{age} * 3')) as object
      const second = await setup(tripled, { stored: log })
      expect(second.model().data).toEqual({ name: 'Anon', age: 4, double: 12 })
      expect(second.last().data).toEqual(second.model().data)
      expect(second.log()).toContainEqual(
        expect.objectContaining({ payload: { name: 'double', value: 12, derived: true } }),
      )
    })

    it('sends nothing while looking back, and the jump with the next edit', async () => {
      const { model, rows, fixture, http, settle, appended } = await setup(json, { stored: [] })
      model().setValue('age', 4)
      model().setValue('name', 'Ada')
      void fixture.componentInstance.flush()
      expect(await appended()).toEqual([0, 1, 2, 3])

      rows()[1].click()
      void fixture.componentInstance.flush()
      await settle()
      http.expectNone({ method: 'POST', url: COMMANDS_URL })

      model().setValue('name', 'Bo')
      void fixture.componentInstance.flush()
      expect(await appended()).toEqual([4, 5])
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
      http.expectNone({ method: 'POST', url: COMMANDS_URL })
      expect(log().map((e) => e.command)).toEqual(['StartForm', 'ChangeAnswer', 'ChangeAnswer'])
    })

    it('sends its stream and beacon through an injected transport', async () => {
      const fetch = vi.fn()
      vi.stubGlobal('fetch', fetch)
      const stream = { open: vi.fn(), close: vi.fn() }
      const page = { hidden: false, watch: () => () => undefined }
      const { unsent } = browserTransport
      const transport: SurveyTransport = {
        page,
        stream: vi.fn(() => stream),
        beacon: vi.fn(),
        unsent,
      }
      const { fixture } = await setup(json, { stored: [], transport })

      expect(stream.open).toHaveBeenCalledWith(`${COMMANDS_URL}/stream`)
      fixture.destroy()
      expect(transport.beacon).toHaveBeenCalledWith(COMMANDS_URL, {
        commands: [
          expect.objectContaining({ seq: 0, command: 'StartForm' }),
          expect.objectContaining({ seq: 1, command: 'CloseForm' }),
        ],
      })
      expect(stream.close).toHaveBeenCalled()
      expect(fetch).not.toHaveBeenCalled()
    })

    describe('with a place for unsent events', () => {
      const event = (seq: number, name: string, value: unknown, s: number): RespondentCommand => ({
        seq,
        at: new Date(Date.UTC(2026, 0, 1, 0, 0, s)).toISOString(),
        command: 'ChangeAnswer',
        payload: { name, value },
      })
      const started: RespondentCommand = {
        seq: 0,
        at: '2026-01-01T00:00:00.000Z',
        command: 'StartForm',
        payload: { data: {}, pageNo: 0, formHash: formHash(json) },
      }
      const withUnsent = (kept: RespondentCommand[]) => {
        const save = vi.fn()
        const transport: SurveyTransport = {
          page: { hidden: false, watch: () => () => undefined },
          stream: () => ({ open: vi.fn(), close: vi.fn() }),
          beacon: vi.fn(),
          unsent: { load: () => of(kept), save },
        }
        return { save, transport }
      }

      it('saves each event at once, and forgets it when the server has it', async () => {
        const { save, transport } = withUnsent([])
        const { fixture, model, log, appended } = await setup(json, { stored: [], transport })
        const link = { tenant: 'org', token: TOKEN }
        model().setValue('name', 'Ann')
        const saved = save.mock.calls.flatMap(([, change]) => change.commands)
        expect(saved.map((e: RespondentCommand) => e.command)).toEqual([
          'StartForm',
          'ChangeAnswer',
        ])
        void fixture.componentInstance.flush()
        await appended()
        expect(save).toHaveBeenLastCalledWith(link, {
          through: log().at(-1)!.seq,
          commands: [],
          replace: false,
        })
      })

      it('goes on with events of an earlier visit, behind what others stored', async () => {
        const { save, transport } = withUnsent([event(1, 'name', 'Ann', 20)])
        const { fixture, model, log, appended } = await setup(json, {
          stored: [started, event(1, 'age', 7, 5)],
          transport,
        })
        expect(model().data).toMatchObject({ name: 'Ann', age: 7 })
        expect(log().map((e) => e.seq)).toEqual(log().map((_, i) => i))
        expect(save.mock.calls[0][1]).toMatchObject({
          through: 1,
          replace: true,
          commands: [{ seq: 2, payload: { name: 'name', value: 'Ann' } }],
        })
        void fixture.componentInstance.flush()
        expect((await appended())[0]).toBe(2)
      })
    })

    it('follows an injected page lifecycle, not the document', async () => {
      let on!: PageEvents
      const unwatch = vi.fn()
      const page = {
        hidden: false,
        watch: (events: PageEvents) => {
          on = events
          return unwatch
        },
      }
      const stream = { open: vi.fn(), close: vi.fn() }
      const { unsent } = browserTransport
      const transport: SurveyTransport = { page, stream: () => stream, beacon: vi.fn(), unsent }
      const { fixture, http, log, appended, settle } = await setup(json, { stored: [], transport })
      const beaconed = () =>
        (vi.mocked(transport.beacon).mock.lastCall![1] as { commands: RespondentCommand[] })
          .commands

      document.dispatchEvent(new Event('visibilitychange'))
      window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }))
      expect(transport.beacon).not.toHaveBeenCalled()
      expect(log()).toHaveLength(1)

      page.hidden = true
      on.hidden()
      expect(stream.close).toHaveBeenCalledTimes(1)
      expect(beaconed().map((e) => e.command)).toEqual(['StartForm'])

      page.hidden = false
      on.shown()
      expect(stream.open).toHaveBeenCalledTimes(2)
      await appended()
      await settle()
      http.expectOne({ method: 'GET', url: `${COMMANDS_URL}?after=0` }).flush([])
      await settle()

      on.closed()
      expect(beaconed().map((e) => e.command)).toEqual(['CloseForm'])
      expect(stream.close).toHaveBeenCalledTimes(2)
      fixture.destroy()
      expect(unwatch).toHaveBeenCalled()
      expect(log().map((e) => e.command)).toEqual(['StartForm', 'CloseForm'])
    })

    it('beacons the queue when the page is hidden and when it is destroyed', async () => {
      const fetch = vi.fn(() => Promise.resolve(new Response(null, { status: 204 })))
      vi.stubGlobal('fetch', fetch)
      const { fixture } = await setup(json, { stored: [] })

      Object.defineProperty(document, 'visibilityState', { value: 'hidden', configurable: true })
      document.dispatchEvent(new Event('visibilitychange'))
      expect(fetch).toHaveBeenCalledWith(
        COMMANDS_URL,
        expect.objectContaining({ method: 'POST', keepalive: true }),
      )
      const body = JSON.parse(
        (fetch.mock.calls[0] as unknown as [string, RequestInit])[1].body as string,
      )
      expect(body.commands.map((e: RespondentCommand) => e.seq)).toEqual([0])

      fixture.destroy()
      expect(fetch).toHaveBeenCalledTimes(2)
      const last = JSON.parse(
        (fetch.mock.calls[1] as unknown as [string, RequestInit])[1].body as string,
      ) as { commands: RespondentCommand[] }
      expect(last.commands.map((e) => [e.seq, e.command])).toEqual([
        [0, 'StartForm'],
        [1, 'CloseForm'],
      ])
    })

    it('records closed on page hide, opened on a back/forward cache restore, once each', async () => {
      const fetch = vi.fn(() => Promise.resolve(new Response(null, { status: 204 })))
      vi.stubGlobal('fetch', fetch)
      const { log } = await setup(json, { stored: [] })
      const types = () => log().map((e) => e.command)

      window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }))
      window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }))
      expect(types()).toEqual(['StartForm', 'CloseForm'])
      expect(fetch).toHaveBeenCalledTimes(2)

      window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: false }))
      expect(types()).toEqual(['StartForm', 'CloseForm'])
      window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }))
      window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }))
      expect(types()).toEqual(['StartForm', 'CloseForm', 'OpenForm'])
    })

    it('does not record closed after completed', async () => {
      vi.stubGlobal(
        'fetch',
        vi.fn(() => Promise.resolve(new Response(null, { status: 204 }))),
      )
      const { model, fixture, log, appended, settle } = await setup(json, { stored: [] })
      model().doComplete()
      await settle()
      await appended()
      fixture.destroy()
      expect(log().map((e) => e.command)).toEqual(['StartForm', 'CompleteForm'])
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
      const { model, log, last, jump, el } = await setup()
      const looking = () => {
        TestBed.tick()
        return !!el.querySelector('[data-testid="history-viewing"]')
      }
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
          const before = log().length
          jump(pickOne(log()).seq)
          // Looking back logs nothing, so the log only catches up with the next change.
          expect(
            log()
              .slice(before)
              .some((e) => e.command === 'JumpTo'),
          ).toBe(false)
          continue
        }
        if (looking()) continue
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
