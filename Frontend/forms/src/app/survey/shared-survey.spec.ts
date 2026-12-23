import { TestBed } from '@angular/core/testing'
import { By } from '@angular/platform-browser'
import { defer, of, throwError } from 'rxjs'
import type { Model } from 'survey-core'
import { PublicService, type ShareLink } from '@/api/public.service'
import { canonicalJson, fold, type RespondentCommand } from '@/lib/respondent-commands'
import { FakeEventSource } from '@/testing/event-source'
import { RecordedSurvey } from './recorded-survey'
import { SurveyRenderer } from './survey-renderer'

// Several browsers on one form, against a small copy of the server's append rule.

beforeAll(() => {
  globalThis.ResizeObserver ??= class {
    observe = vi.fn()
    unobserve = vi.fn()
    disconnect = vi.fn()
  }
})
beforeEach(() =>
  vi.stubGlobal(
    'fetch',
    vi.fn(() => Promise.resolve(new Response())),
  ),
)
afterEach(() => vi.unstubAllGlobals())

const json = {
  pages: [
    {
      name: 'p1',
      elements: [
        { type: 'text', name: 'a', inputType: 'number', defaultValue: 1 },
        { type: 'text', name: 'b', inputType: 'number' },
        { type: 'expression', name: 'sum', expression: '{a} + {b}' },
        { type: 'radiogroup', name: 'pick', choices: ['x', 'y'], hasComment: true },
      ],
    },
    { name: 'p2', elements: [{ type: 'text', name: 'c' }] },
  ],
}

/** The share token stands for the browser here: every token opens the same form. */
class SharedForm {
  log: (RespondentCommand & { by: string })[] = []
  submittedAt: string | null = null
  offline = false

  listCommands = ({ token }: ShareLink, after = -1) =>
    defer(() =>
      of(
        structuredClone(
          this.log.filter(
            (e) => e.seq > after && (!this.submittedAt || e.command === 'CompleteForm'),
          ),
        ).map(({ by, ...e }) => ({
          ...e,
          visitor: `code-${by}`,
          mine: by === token,
        })),
      ),
    )
  appendCommands = ({ token }: ShareLink, events: RespondentCommand[]) =>
    defer(() => {
      const key = (e: RespondentCommand) => canonicalJson([e.command, e.at, e.payload])
      const clash = events.some((e) => {
        const stored = this.log.find((s) => s.seq === e.seq)
        return stored && key(stored) !== key(e)
      })
      if (this.offline || this.submittedAt || clash) return throwError(() => new Error('refused'))
      for (const e of structuredClone(events))
        if (!this.log.some((s) => s.seq === e.seq)) this.log.push({ ...e, by: token })
      for (const s of FakeEventSource.open) s.changed({ seq: this.log.length - 1 })
      return of(undefined)
    })
  getForm = () => defer(() => of({ submittedAt: this.submittedAt }))
  commandsUrl = () => '/commands'
  streamUrl = () => '/commands/stream'
  data = () => fold(this.log).at(-1)?.data
}

async function settle() {
  for (let i = 0; i < 3; i++) {
    await new Promise((resolve) => setTimeout(resolve))
    TestBed.tick()
  }
}

function setup() {
  const server = new SharedForm()
  TestBed.configureTestingModule({ providers: [{ provide: PublicService, useValue: server }] })
  const open = async (token: string) => {
    const fixture = TestBed.createComponent(RecordedSurvey)
    fixture.componentRef.setInput('surveyJson', json)
    fixture.componentRef.setInput('link', { tenant: 'org', token })
    fixture.detectChanges()
    await settle()
    const component = fixture.componentInstance
    const completed: object[] = []
    const elsewhere: unknown[] = []
    component.complete.subscribe((d) => completed.push(d))
    component.submittedElsewhere.subscribe((f) => elsewhere.push(f))
    const renderer = fixture.debugElement.query(By.directive(SurveyRenderer))
      .componentInstance as unknown as { model: () => Model }
    return {
      fixture,
      component,
      completed,
      elsewhere,
      el: fixture.nativeElement as HTMLElement,
      model: () => renderer.model(),
      jump: (seq: number) => (component as unknown as { jumpTo(s: number): void }).jumpTo(seq),
      sync: async () => {
        await (component as unknown as { sync(): Promise<void> }).sync()
        await settle()
      },
    }
  }
  return { server, open }
}

describe('two browsers on one form', () => {
  it('opened at the same time: one start, both answers kept, both surveys equal', async () => {
    const { server, open } = setup()
    const [ada, bob] = [await open('ada'), await open('bob')]
    ada.model().setValue('a', 2)
    bob.model().setValue('b', 5)
    await ada.sync()
    await bob.sync()
    await ada.sync()

    expect(server.log.map((e) => e.command).filter((t) => t === 'StartForm')).toHaveLength(1)
    expect(server.log.map((e) => e.seq)).toEqual(server.log.map((_, i) => i))
    for (const { model } of [ada, bob]) expect(model().data).toEqual({ a: 2, b: 5, sum: 7 })
  })

  it('names each user in the history', async () => {
    const { open } = setup()
    const ada = await open('ada')
    ada.model().setValue('a', 2)
    await ada.sync()
    const bob = await open('bob')
    bob.model().setValue('b', 5)
    await bob.sync()
    await ada.sync()

    const names = (el: HTMLElement) =>
      [...el.querySelectorAll('[data-testid="history-user"]')].map((e) => e.textContent!.trim())
    // Newest first: b, OpenForm, a, start.
    expect(names(ada.el)).toEqual(['User 2', 'User 2', 'You', 'You'])
    expect(names(bob.el)).toEqual(['You', 'You', 'User 1', 'User 1'])
  })

  it('does not move the page of the other person', async () => {
    const { open } = setup()
    const [ada, bob] = [await open('ada'), await open('bob')]
    ada.model().nextPage()
    ada.model().setValue('c', 'hi')
    await ada.sync()
    await bob.sync()
    expect(bob.model().currentPageNo).toBe(0)
    expect(bob.model().getValue('c')).toBe('hi')
  })

  it('merges comments and cleared answers', async () => {
    const { open } = setup()
    const [ada, bob] = [await open('ada'), await open('bob')]
    ada.model().getQuestionByName('pick').comment = 'because'
    ada.model().clearValue('a')
    await ada.sync()
    await bob.sync()
    expect(bob.model().getQuestionByName('pick').comment).toBe('because')
    expect(bob.model().getValue('a')).toBeUndefined()
  })

  it('keeps an older point on screen while others go on, then shows their answers', async () => {
    const { open } = setup()
    const ada = await open('ada')
    ada.model().setValue('a', 2)
    ada.model().setValue('a', 3)
    await ada.sync()
    ada.jump(0)
    const bob = await open('bob')
    bob.model().setValue('b', 5)
    await bob.sync()
    await ada.sync()
    expect(ada.model().getValue('a')).toBe(1)
    expect(ada.model().getValue('b')).toBeUndefined()
    const back = [...ada.el.querySelectorAll('button')].find((b) =>
      b.textContent!.includes('Back to latest'),
    )!
    back.click()
    expect(ada.model().data).toEqual({ a: 3, b: 5, sum: 8 })
  })

  it('submits the answers of both, also one that arrives during the submit', async () => {
    const { server, open } = setup()
    const [ada, bob] = [await open('ada'), await open('bob')]
    await ada.sync()
    ada.model().setValue('a', 2)
    bob.model().setValue('b', 5)
    await bob.sync()
    // Ada has not pulled Bob's answer: the first send is refused, then merged.
    ada.model().doComplete()
    await settle()
    expect(ada.completed).toHaveLength(1)
    expect(ada.completed[0]).toMatchObject({ a: 2, b: 5 })
    expect(ada.completed[0]).toEqual(server.data())
    expect(server.log.at(-1)!.command).toBe('CompleteForm')
  })

  it('logs what an expression recomputed to from the answers of both, before it completes', async () => {
    const { server, open } = setup()
    const [ada, bob] = [await open('ada'), await open('bob')]
    bob.model().setValue('b', 5)
    await bob.sync()
    ada.model().setValue('a', 2)
    await ada.sync()
    ada.model().doComplete()
    await settle()
    const tail = server.log.slice(-2)
    expect(tail[0]).toMatchObject({
      command: 'ChangeAnswer',
      payload: { name: 'sum', value: 7, derived: true },
    })
    expect(tail[1].command).toBe('CompleteForm')
    expect(server.data()).toEqual({ a: 2, b: 5, sum: 7 })
  })

  it('tells an open page that someone else submitted the form', async () => {
    const { server, open } = setup()
    const [ada, bob] = [await open('ada'), await open('bob')]
    await bob.sync()
    ada.model().doComplete()
    await settle()
    // Their CompleteForm is there, their submit is not yet.
    await bob.sync()
    expect(bob.elsewhere).toEqual([])
    server.submittedAt = '2026-01-01T00:00:00Z'
    await bob.sync()
    await bob.sync()
    expect(bob.elsewhere).toEqual([{ submittedAt: server.submittedAt }])
  })

  // After the submit the server returns only `CompleteForm`, without the answers before it.
  it('also when the page missed everything before the submit', async () => {
    const { server, open } = setup()
    const [ada, bob] = [await open('ada'), await open('bob')]
    await bob.sync()
    ada.model().setValue('a', 2)
    ada.model().doComplete()
    await settle()
    server.submittedAt = '2026-01-01T00:00:00Z'
    await bob.sync()
    expect(bob.elsewhere).toHaveLength(1)
    expect(bob.model().getValue('a')).toBe(1)
  })

  it('two pages with an expression that never agrees do not answer each other for ever', async () => {
    const { server, open } = setup()
    const [ada, bob] = [await open('ada'), await open('bob')]
    ada.model().setValue('a', 2)
    bob.model().setValue('b', 5)
    for (let i = 0; i < 3; i++) for (const p of [ada, bob]) await p.sync()
    const size = server.log.length
    for (let i = 0; i < 3; i++) for (const p of [ada, bob]) await p.sync()
    expect(server.log).toHaveLength(size)
  })

  it('agree after random edits, jumps, outages and syncs, and lose no event', async () => {
    for (const seed of [1, 2, 3, 4]) {
      TestBed.resetTestingModule()
      const { server, open } = setup()
      const people = [await open('ada'), await open('bob'), await open('cy')]
      const random = mulberry32(seed)
      const pick = <T>(xs: readonly T[]) => xs[Math.floor(random() * xs.length)]
      let edits = 0
      for (let i = 0; i < 60; i++) {
        const p = pick(people)
        const op = random()
        server.offline = random() < 0.1
        if (op < 0.5) {
          // Unique, so every edit is a change.
          p.model().setValue(pick(['a', 'b', 'c']), 1000 + i)
          edits++
        } else if (op < 0.6) p.jump(pick(p.component.log()).seq)
        else await p.sync()
      }
      server.offline = false
      // Looking back ends with an edit, so everyone is on the latest point.
      for (const p of people) {
        p.model().setValue('c', `end ${edits++}`)
      }
      for (let i = 0; i < 3; i++) for (const p of people) await p.sync()

      const stored = server.log.filter((e) => e.command === 'ChangeAnswer' && !e.payload.derived)
      expect({ seed, edits: stored.length }).toEqual({ seed, edits })
      expect(server.log.map((e) => e.seq)).toEqual(server.log.map((_, i) => i))
      const answers = { ...server.data() }
      delete answers['sum']
      for (const p of people) {
        expect(p.component.log().map((e) => e.seq)).toEqual(server.log.map((e) => e.seq))
        const { sum, ...own } = p.model().data
        expect({ seed, own }).toEqual({ seed, own: answers })
        expect(sum).toBe((Number(own.a) || 0) + (Number(own.b) || 0))
      }
    }
  }, 30_000)
})

describe('two browsers that only hear signals', () => {
  beforeEach(() => {
    FakeEventSource.all = []
    vi.stubGlobal('EventSource', FakeEventSource)
  })

  it('agree soon after random edits, without the 30 s load, and lose no event', async () => {
    const { server, open } = setup()
    const people = [await open('ada'), await open('bob'), await open('cy')]
    expect(FakeEventSource.open).toHaveLength(3)
    const random = mulberry32(7)
    for (let i = 0; i < 40; i++) {
      const p = people[Math.floor(random() * 3)]
      p.model().setValue(['a', 'b', 'c'][Math.floor(random() * 3)], 1000 + i)
      // Longer than a send delay now and then, so sends and signals cross the edits.
      if (random() < 0.2) await new Promise((resolve) => setTimeout(resolve, 350))
    }
    const edits = () => server.log.filter((e) => e.command === 'ChangeAnswer' && !e.payload.derived)
    await vi.waitFor(() => {
      expect(edits()).toHaveLength(40)
      for (const p of people) expect(p.component.log()).toHaveLength(server.log.length)
    }, 5000)
    const { a, b, c } = server.data()!
    for (const p of people) expect(p.model().data).toMatchObject({ a, b, c })
  }, 30_000)
})

/** A small seeded PRNG, so a failing sequence can be replayed from its seed. */
function mulberry32(seed: number) {
  let t = seed
  return () => {
    t = (t + 0x6d2b79f5) | 0
    let r = Math.imul(t ^ (t >>> 15), 1 | t)
    r = (r + Math.imul(r ^ (r >>> 7), 61 | r)) ^ r
    return ((r ^ (r >>> 14)) >>> 0) / 4294967296
  }
}
