import { provideHttpClient } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { By } from '@angular/platform-browser'
import type { Model } from 'survey-core'
import type { RespondentCommand } from '@/lib/respondent-commands'
import { FakeEventSource } from '@/testing/event-source'
import { RecordedSurvey } from './recorded-survey'
import { SurveyRenderer } from './survey-renderer'

// When an open form sends and loads: on changes, on signals from the stream, and on its timers.

const URL = '/api/tenants/org/forms/by-token/tok/commands'
const json = {
  elements: [
    { type: 'text', name: 'a' },
    { type: 'text', name: 'b' },
  ],
}
const other = (seq: number, name: string, value: string): RespondentCommand => ({
  seq,
  at: '2026-01-01T00:00:00Z',
  command: 'ChangeAnswer',
  payload: { name, value },
})

beforeAll(() => {
  globalThis.ResizeObserver ??= class {
    observe = vi.fn()
    unobserve = vi.fn()
    disconnect = vi.fn()
  }
})
beforeEach(() => {
  FakeEventSource.all = []
  vi.stubGlobal('EventSource', FakeEventSource)
  vi.stubGlobal(
    'fetch',
    vi.fn(() => Promise.resolve(new Response())),
  )
  vi.useFakeTimers({
    toFake: ['setTimeout', 'clearTimeout', 'setInterval', 'clearInterval', 'Date'],
  })
})
afterEach(() => {
  setHidden(false)
  TestBed.resetTestingModule()
  vi.useRealTimers()
  vi.unstubAllGlobals()
})

function setHidden(hidden: boolean) {
  Object.defineProperty(document, 'hidden', { value: hidden, configurable: true })
  Object.defineProperty(document, 'visibilityState', {
    value: hidden ? 'hidden' : 'visible',
    configurable: true,
  })
}

/** A form that is open, with its `StartForm` event stored as seq 0. */
async function setup() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting()],
  })
  const http = TestBed.inject(HttpTestingController)
  const fixture = TestBed.createComponent(RecordedSurvey)
  fixture.componentRef.setInput('surveyJson', json)
  fixture.componentRef.setInput('link', { tenant: 'org', token: 'tok' })
  const elsewhere: unknown[] = []
  fixture.componentInstance.submittedElsewhere.subscribe((f) => elsewhere.push(f))
  const wait = async (ms = 0) => {
    await vi.advanceTimersByTimeAsync(ms)
    TestBed.tick()
    await vi.advanceTimersByTimeAsync(0)
  }
  const loads = () => http.match((r) => r.method === 'GET' && r.url === URL)
  const load = async (events: RespondentCommand[], after: number) => {
    const [req, ...rest] = loads()
    expect(rest).toHaveLength(0)
    expect(req.request.params.get('after')).toBe(String(after))
    req.flush(events)
    await wait()
  }
  const sends = () => http.match({ method: 'POST', url: URL })
  /** Answers the one pending append and returns its seqs. */
  const sent = async (status = 204) => {
    const [req, ...rest] = sends()
    expect(rest).toHaveLength(0)
    const seqs = (req.request.body as { commands: RespondentCommand[] }).commands.map((e) => e.seq)
    req.flush(null, { status, statusText: 'x' })
    await wait()
    return seqs
  }
  const model = () =>
    (
      fixture.debugElement.query(By.directive(SurveyRenderer)).componentInstance as unknown as {
        model: () => Model
      }
    ).model()
  fixture.detectChanges()
  await wait()
  http.expectOne(URL).flush([])
  await wait()
  await wait(300)
  expect(await sent()).toEqual([0])
  const stream = () => FakeEventSource.open[0]
  return { fixture, http, wait, loads, load, sends, sent, model, stream, elsewhere }
}

describe('sending', () => {
  it('waits for a short pause between changes', async () => {
    const { model, wait, sends, sent } = await setup()
    model().setValue('a', '1')
    await wait(200)
    model().setValue('a', '2')
    await wait(299)
    expect(sends()).toHaveLength(0)
    await wait(1)
    expect(await sent()).toEqual([1, 2])
  })

  it('sends after a second at most when the changes do not pause', async () => {
    const { model, wait, sends } = await setup()
    for (let i = 0; i < 4; i++) {
      model().setValue('a', `${i}`)
      await wait(249)
    }
    expect(sends()).toHaveLength(0)
    await wait(4)
    expect(sends()).toHaveLength(1)
  })

  it('tries a failed send again after 3 s', async () => {
    const { model, wait, load, loads, sends, sent, http } = await setup()
    model().setValue('a', '1')
    await wait(300)
    expect(await sent(500)).toEqual([1])
    await load([], 0)
    http.expectOne('/api/tenants/org/forms/by-token/tok').flush({ submittedAt: null })
    await wait(2999)
    expect(sends()).toHaveLength(0)
    await wait(1)
    expect(await sent()).toEqual([1])
    expect(loads()).toHaveLength(0)
  })

  it('that the server refuses is not tried again, and the page says so', async () => {
    const { fixture, model, wait, load, loads, sends, http } = await setup()
    model().setValue('a', '1')
    await wait(300)
    sends()[0].flush(
      { detail: 'A form stores at most 50 MB of changes.' },
      { status: 400, statusText: 'Bad Request' },
    )
    await wait()
    await load([], 0)
    http.expectOne('/api/tenants/org/forms/by-token/tok').flush({ submittedAt: null })
    await wait()
    fixture.detectChanges()
    const alert = (fixture.nativeElement as HTMLElement).querySelector('[role=alert]')
    expect(alert?.textContent).toContain('A form stores at most 50 MB of changes.')
    model().setValue('b', '2')
    await wait(10_000)
    expect(sends()).toHaveLength(0)
    loads()
  })
})

describe('a signal', () => {
  it('loads the new events, but not for a seq this page has', async () => {
    const { stream, wait, load, loads, model } = await setup()
    expect(stream().url).toBe(`${URL}/stream`)
    stream().changed({ seq: 0 })
    await wait()
    expect(loads()).toHaveLength(0)
    stream().changed({ seq: 1 })
    await wait()
    await load([other(1, 'b', 'Bob')], 0)
    expect(model().getValue('b')).toBe('Bob')
    await wait(29_000)
    expect(loads()).toHaveLength(0)
  })

  it('for its own change, heard before the answer to the send, loads nothing', async () => {
    const { stream, wait, loads, model, sent } = await setup()
    model().setValue('a', '1')
    await wait(300)
    stream().changed({ seq: 1 })
    await wait()
    expect(await sent()).toEqual([1])
    expect(loads()).toHaveLength(0)
  })

  it('during a load is not lost', async () => {
    const { stream, wait, load, model } = await setup()
    stream().changed({ seq: 1 })
    await wait()
    stream().changed({ seq: 2 })
    await load([other(1, 'b', 'one')], 0)
    await load([other(2, 'b', 'two')], 1)
    expect(model().getValue('b')).toBe('two')
  })

  it('during the 30 s load is not lost', async () => {
    const { stream, wait, load, model } = await setup()
    await wait(30_000)
    // The server read the log for this load just before someone stored seq 1.
    stream().changed({ seq: 1 })
    await load([], 0)
    await load([other(1, 'b', 'one')], 0)
    expect(model().getValue('b')).toBe('one')
  })

  it('during a jump is handled when the jump lands', async () => {
    const { fixture, stream, wait, load, loads, model, sent } = await setup()
    model().setValue('a', '1')
    model().setValue('a', '2')
    await wait(300)
    await sent()
    vi.stubGlobal('matchMedia', () => ({ matches: true }))
    ;(fixture.componentInstance as unknown as { jumpTo(seq: number): void }).jumpTo(0)
    stream().changed({ seq: 3 })
    await wait()
    expect(loads()).toHaveLength(0)
    await wait(1000)
    await load([other(3, 'b', 'Bob')], 2)
    expect(fixture.componentInstance.log().at(-1)).toMatchObject({ seq: 3 })
  })

  it('is followed up after 3 s when the load fails', async () => {
    const { stream, wait, load, loads } = await setup()
    stream().changed({ seq: 1 })
    await wait()
    loads()[0].flush(null, { status: 500, statusText: 'x' })
    await wait(3000)
    await load([other(1, 'b', 'Bob')], 0)
  })

  it('that the form was submitted closes it here, also after a failed check', async () => {
    const { stream, wait, http, elsewhere } = await setup()
    const source = stream()
    source.changed({ submitted: true })
    await wait()
    http.expectOne((r) => r.url === URL).flush([])
    await wait()
    http
      .expectOne('/api/tenants/org/forms/by-token/tok')
      .flush(null, { status: 500, statusText: 'x' })
    await wait(3000)
    const form = { submittedAt: '2026-01-01T00:00:00Z' }
    http.expectOne('/api/tenants/org/forms/by-token/tok').flush(form)
    await wait()
    expect(elsewhere).toEqual([form])
    expect(source.readyState).toBe(FakeEventSource.CLOSED)
    await wait(60_000)
    http.verify()
  })
})

describe('without signals', () => {
  it('loads every 30 s and replaces a stream that the browser gave up on', async () => {
    const { stream, wait, load, loads } = await setup()
    stream().close()
    await wait(29_000)
    expect(loads()).toHaveLength(0)
    await wait(1000)
    await load([], 0)
    expect(FakeEventSource.open).toHaveLength(1)
  })

  it('is quiet while hidden, and loads when the page is shown again', async () => {
    const { http, wait, load } = await setup()
    setHidden(true)
    document.dispatchEvent(new Event('visibilitychange'))
    expect(FakeEventSource.open).toHaveLength(0)
    await wait(120_000)
    http.verify()
    setHidden(false)
    document.dispatchEvent(new Event('visibilitychange'))
    await wait()
    expect(FakeEventSource.open).toHaveLength(1)
    await load([], 0)
  })

  it('ends with the page, and starts again when the browser restores it from its cache', async () => {
    const { wait, load } = await setup()
    window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }))
    expect(FakeEventSource.open).toHaveLength(0)
    window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }))
    expect(FakeEventSource.open).toHaveLength(1)
    await wait()
    const http = TestBed.inject(HttpTestingController)
    // The `CloseForm` and `OpenForm` events go out first, then the page looks for news.
    http.expectOne({ method: 'POST', url: URL }).flush(null, { status: 204, statusText: 'x' })
    await wait()
    await load([], 2)
  })

  it('closes the stream with the page', async () => {
    const { fixture } = await setup()
    fixture.destroy()
    expect(FakeEventSource.open).toHaveLength(0)
  })
})
