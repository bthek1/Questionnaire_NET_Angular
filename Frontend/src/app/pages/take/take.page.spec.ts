import { TestBed } from '@angular/core/testing'
import { By } from '@angular/platform-browser'
import { TakePage } from './take.page'
import { renderPage } from '@/testing/page'
import { RecordedSurvey } from '@/survey/recorded-survey'
import type { Form } from '@/types'

const TOKEN = 'token-abc'
const BY_TOKEN = `/forms/by-token/${TOKEN}`
const PRIOR = `${BY_TOKEN}/prior-answers`
const EVENTS = `${BY_TOKEN}/events`

function instance(overrides: Partial<Form> = {}): Form {
  return {
    id: 'q1',
    formTypeId: 't1',
    formType: {
      id: 't1',
      title: 'Mood Check',
      formJson: {
        title: 'Mood Check',
        pages: [{ name: 'p1', elements: [{ type: 'rating', name: 'mood' }] }],
        calculatedValues: [{ name: 'mood_score', expression: '{mood} * 2' }],
      },
      createdAt: '',
      updatedAt: '',
    },
    name: 'Run',
    shareToken: TOKEN,
    answers: {},
    metrics: {},
    startedAt: null,
    submittedAt: null,
    surveyJsonSnapshot: {},
    isPublic: false,
    isPublicResponse: false,
    canBePublic: true,
    createdAt: '',
    updatedAt: '',
    ...overrides,
  }
}

async function setup(q: Form | number = instance()) {
  const page = await renderPage(TakePage, { id: TOKEN }, [RecordedSurvey])
  await page.respond('GET', PRIOR, { answers: {} })
  await page.respond('GET', BY_TOKEN, q)
  // RecordedSurvey loads the stored log only when it renders the survey.
  for (const req of page.http.match({ method: 'GET', url: `/api${EVENTS}` })) req.flush([])
  await page.settle()
  // The real renderer reports ready before any answer; RecordedSurvey starts the log then.
  page.survey()?.ready.emit({ data: {}, pageNo: 0 })
  await page.settle()
  return page
}

describe('TakePage', () => {
  it('shows the loading state while fetching', async () => {
    const { text, http } = await renderPage(TakePage, { id: TOKEN }, [RecordedSurvey])
    expect(text()).toContain('Loading form')
    http.match(() => true)
  })

  it('shows not found when the token is unknown', async () => {
    const { text } = await setup(404)
    expect(text()).toContain('Form not found.')
  })

  it('shows already submitted when submittedAt is set', async () => {
    const { text, survey } = await setup(instance({ submittedAt: '2026-01-01T00:00:00Z' }))
    expect(text()).toContain('Already submitted')
    expect(survey()).toBeUndefined()
  })

  it('links back to the form list only from a public response', async () => {
    const done = { submittedAt: '2026-01-01T00:00:00Z' }
    const visitor = await setup(instance({ ...done, isPublicResponse: true }))
    expect(visitor.button('See more forms')[0].getAttribute('href')).toBe('/forms')
    TestBed.resetTestingModule()
    const invited = await setup(instance(done))
    expect(invited.text()).not.toContain('See more forms')
  })

  it('shows a message when the type has no survey content', async () => {
    const q = instance()
    q.formType!.formJson = undefined as unknown as Record<string, unknown>
    const { text } = await setup(q)
    expect(text()).toContain('This form has no survey content yet.')
  })

  it('waits for prior answers before rendering the survey', async () => {
    const page = await renderPage(TakePage, { id: TOKEN }, [RecordedSurvey])
    await page.respond('GET', BY_TOKEN, instance())
    expect(page.text()).toContain('Mood Check')
    expect(page.survey()).toBeUndefined()
    await page.respond('GET', PRIOR, { answers: { mood: 3 } })
    await page.respond('GET', EVENTS, [])
    expect(page.survey()?.priorAnswers()).toEqual({ mood: 3 })
  })

  it('renders the survey with the history panel', async () => {
    const { survey, fixture } = await setup()
    expect(survey()).toBeDefined()
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('[data-testid="history-panel"]'),
    ).not.toBeNull()
  })

  it('renders the title and the survey', async () => {
    const { text, survey } = await setup()
    expect(text()).toContain('Mood Check')
    expect(survey()?.surveyJson()).toEqual(instance().formType!.formJson)
  })

  it('submits answers with evaluated metrics, then thanks the respondent', async () => {
    const { survey, respond, text, settle } = await setup()
    survey()!.complete.emit({ mood: 4 })
    await settle()
    // The log goes first, so the server can compare it with the answers.
    const sent = await respond('POST', EVENTS)
    expect((sent.body as { events: { type: string }[] }).events.map((e) => e.type)).toEqual([
      'started',
      'completed',
    ])
    const req = await respond('PATCH', `${BY_TOKEN}/submit`, instance({ submittedAt: 'now' }))
    expect(req.body).toEqual({ answers: { mood: 4 }, metrics: { mood_score: 8 } })
    expect(text()).toContain('Thank you!')
    expect(text()).not.toContain('Already submitted')
  })

  it('submits empty metrics when there are no calculated values', async () => {
    const q = instance()
    q.formType!.formJson = { pages: [] }
    const { survey, respond, settle } = await setup(q)
    survey()!.complete.emit({ a: 1 })
    await settle()
    await respond('POST', EVENTS)
    const req = await respond('PATCH', `${BY_TOKEN}/submit`, q)
    expect(req.body).toEqual({ answers: { a: 1 }, metrics: {} })
  })

  it('shows an error when submit fails, and Try again resets it', async () => {
    const { survey, respond, text, settle, fixture } = await setup()
    survey()!.complete.emit({ mood: 1 })
    await settle()
    await respond('POST', EVENTS)
    await respond('PATCH', `${BY_TOKEN}/submit`, 500)
    await respond('GET', BY_TOKEN, instance())
    expect(text()).toContain('Something went wrong submitting your response.')
    ;(fixture.nativeElement as HTMLElement).querySelector('button')!.click()
    await settle()
    await respond('GET', EVENTS, [])
    expect(survey()).toBeDefined()
  })

  it('says so when someone else submitted the form first', async () => {
    const { survey, respond, text, settle } = await setup()
    survey()!.complete.emit({ mood: 1 })
    await settle()
    await respond('POST', EVENTS)
    await respond('PATCH', `${BY_TOKEN}/submit`, 409)
    await respond('GET', BY_TOKEN, instance({ submittedAt: '2026-01-01T00:00:00Z' }))
    expect(text()).toContain('Already submitted')
    expect(text()).not.toContain('Something went wrong')
  })

  it('closes the form when someone else submits it', async () => {
    const { fixture, text, survey, settle } = await setup()
    const recorded = fixture.debugElement.query(By.directive(RecordedSurvey))
      .componentInstance as RecordedSurvey
    recorded.submittedElsewhere.emit(instance({ submittedAt: '2026-01-01T00:00:00Z' }))
    await settle()
    expect(text()).toContain('Already submitted')
    expect(survey()).toBeUndefined()
  })

  it('passes a JSON with a recipient page through unchanged', async () => {
    const q = instance()
    const json = {
      pages: [
        { name: 'recipient_page', elements: [] },
        { name: 'p1', elements: [] },
      ],
    }
    q.formType!.formJson = json
    const { survey } = await setup(q)
    expect(survey()?.surveyJson()).toEqual(json)
  })
})
