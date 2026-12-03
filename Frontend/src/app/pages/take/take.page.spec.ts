import { TakePage } from './take.page'
import { renderPage } from '@/testing/page'
import type { Questionnaire } from '@/types'

const TOKEN = 'token-abc'
const BY_TOKEN = `/questionnaires/by-token/${TOKEN}/`
const PRIOR = `${BY_TOKEN}prior-answers/`

function instance(overrides: Partial<Questionnaire> = {}): Questionnaire {
  return {
    id: 'q1',
    questionnaireTypeId: 't1',
    questionnaireType: {
      id: 't1',
      title: 'Mood Check',
      questionnaireJson: {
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
    submittedAt: null,
    createdAt: '',
    updatedAt: '',
    ...overrides,
  }
}

async function setup(q: Questionnaire | number = instance()) {
  const page = await renderPage(TakePage, { id: TOKEN })
  await page.respond('GET', PRIOR, { answers: {} })
  await page.respond('GET', BY_TOKEN, q)
  return page
}

describe('TakePage', () => {
  it('shows the loading state while fetching', async () => {
    const { text, http } = await renderPage(TakePage, { id: TOKEN })
    expect(text()).toContain('Loading questionnaire')
    http.match(() => true)
  })

  it('shows not found when the token is unknown', async () => {
    const { text } = await setup(404)
    expect(text()).toContain('Questionnaire not found.')
  })

  it('shows already submitted when submittedAt is set', async () => {
    const { text, survey } = await setup(instance({ submittedAt: '2026-01-01T00:00:00Z' }))
    expect(text()).toContain('Already submitted')
    expect(survey()).toBeUndefined()
  })

  it('shows a message when the type has no survey content', async () => {
    const q = instance()
    q.questionnaireType!.questionnaireJson = undefined as unknown as object
    const { text } = await setup(q)
    expect(text()).toContain('This questionnaire has no survey content yet.')
  })

  it('renders the title and the survey', async () => {
    const { text, survey } = await setup()
    expect(text()).toContain('Mood Check')
    expect(survey()?.surveyJson()).toEqual(instance().questionnaireType!.questionnaireJson)
  })

  it('submits answers with evaluated metrics, then thanks the respondent', async () => {
    const { survey, respond, text, settle } = await setup()
    survey()!.complete.emit({ mood: 4 })
    await settle()
    const req = await respond('PATCH', `${BY_TOKEN}submit/`, instance({ submittedAt: 'now' }))
    expect(req.body).toEqual({ answers: { mood: 4 }, metrics: { mood_score: 8 } })
    expect(text()).toContain('Thank you!')
    expect(text()).not.toContain('Already submitted')
  })

  it('submits empty metrics when there are no calculated values', async () => {
    const q = instance()
    q.questionnaireType!.questionnaireJson = { pages: [] }
    const { survey, respond, settle } = await setup(q)
    survey()!.complete.emit({ a: 1 })
    await settle()
    const req = await respond('PATCH', `${BY_TOKEN}submit/`, q)
    expect(req.body).toEqual({ answers: { a: 1 }, metrics: {} })
  })

  it('shows an error when submit fails, and Try again resets it', async () => {
    const { survey, respond, text, settle, fixture } = await setup()
    survey()!.complete.emit({ mood: 1 })
    await settle()
    await respond('PATCH', `${BY_TOKEN}submit/`, 500)
    expect(text()).toContain('Something went wrong submitting your response.')
    ;(fixture.nativeElement as HTMLElement).querySelector('button')!.click()
    await settle()
    expect(survey()).toBeDefined()
  })

  it('passes a JSON with a recipient page through unchanged', async () => {
    const q = instance()
    const json = { pages: [{ name: 'recipient_page', elements: [] }, { name: 'p1', elements: [] }] }
    q.questionnaireType!.questionnaireJson = json
    const { survey } = await setup(q)
    expect(survey()?.surveyJson()).toEqual(json)
  })
})
