import { makeInstance, makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'
import { RecordedSurvey } from '@/survey/recorded-survey'
import type { Form } from '@/types'
import { NativeChannel } from './native'
import { TakeForm } from './take-form'

const BY_TOKEN = '/tenants/org/forms/by-token/tok'
const COMMANDS = `${BY_TOKEN}/commands`

function instance(overrides: Partial<Form> = {}): Form {
  return makeInstance({
    formType: makeType({
      title: 'Mood Check',
      formJson: {
        pages: [{ name: 'p1', elements: [{ type: 'rating', name: 'mood' }] }],
        calculatedValues: [{ name: 'mood_score', expression: '{mood} * 2' }],
      },
    }),
    shareToken: 'tok',
    ...overrides,
  })
}

async function setup(q: Form | number = instance(), slot = false, canSignIn = false) {
  const send = vi.spyOn(NativeChannel.prototype, 'send').mockImplementation(() => undefined)
  const page = await renderPage(
    TakeForm,
    { link: { tenant: 'org', token: 'tok' }, slot, canSignIn },
    [RecordedSurvey],
  )
  if (!slot) await page.respond('GET', `${BY_TOKEN}/prior-answers`, { answers: {} })
  await page.respond('GET', BY_TOKEN, q)
  for (const req of page.http.match({ method: 'GET', url: `/api${COMMANDS}` })) req.flush([])
  await page.settle()
  page.survey()?.ready.emit({ data: {}, pageNo: 0 })
  await page.settle()
  return { ...page, send }
}

describe('TakeForm', () => {
  afterEach(() => vi.restoreAllMocks())

  it('says when the form is not found', async () => {
    const { text } = await setup(404)
    expect(text()).toContain('Form not found.')
    expect(text()).toContain('The link may be invalid, or the form has been removed or is private.')
    expect(text()).not.toContain('sign in')
  })

  it('asks the app for its sign-in screen, when a visitor does not find the form', async () => {
    const { text, button, send } = await setup(404, false, true)
    expect(text()).toContain('If it belongs to your organisation, sign in to open it.')
    button('Sign in')[0].click()
    expect(send).toHaveBeenCalledWith({ type: 'sign-in' })
  })

  it('says when the form is already submitted', async () => {
    const { text, survey } = await setup(instance({ submittedAt: '2026-01-01T00:00:00Z' }))
    expect(text()).toContain('Already submitted')
    expect(survey()).toBeUndefined()
  })

  it('tells the app when the first question can be answered', async () => {
    const { send } = await setup()
    expect(send).toHaveBeenCalledWith({ type: 'ready' })
  })

  it('submits with metrics after the log, thanks, and tells the app', async () => {
    const { survey, respond, text, settle, send } = await setup()
    expect(text()).toContain('Mood Check')
    survey()!.complete.emit({ mood: 4 })
    await settle()
    await respond('POST', COMMANDS)
    const req = await respond('PATCH', `${BY_TOKEN}/submit`, instance({ submittedAt: 'now' }))
    expect(req.body).toEqual({ answers: { mood: 4 }, metrics: { mood_score: 8 } })
    expect(text()).toContain('Thank you!')
    expect(send).toHaveBeenCalledWith({ type: 'submitted' })
  })

  it('as a battery slot asks for no prior answers and waits for the next form', async () => {
    const { survey, respond, text, settle, send, http } = await setup(instance(), true)
    http.expectNone(`/api${BY_TOKEN}/prior-answers`)
    expect(text()).not.toContain('Mood Check')
    survey()!.complete.emit({ mood: 4 })
    await settle()
    await respond('POST', COMMANDS)
    await respond('PATCH', `${BY_TOKEN}/submit`, instance({ submittedAt: 'now' }))
    expect(text()).toContain('Submitting…')
    expect(text()).not.toContain('Thank you!')
    expect(send.mock.calls.filter(([m]) => m.type === 'submitted')).toHaveLength(1)
  })

  it('as a battery slot goes on when someone else submitted the form', async () => {
    const { text, send } = await setup(instance({ submittedAt: '2026-01-01T00:00:00Z' }), true)
    expect(text()).toContain('Submitting…')
    expect(send).toHaveBeenCalledWith({ type: 'submitted' })
  })

  it('shows the error of a failed submit, and the form when someone else submitted it', async () => {
    const { survey, respond, text, settle, send } = await setup()
    survey()!.complete.emit({ mood: 1 })
    await settle()
    await respond('POST', COMMANDS)
    await respond('PATCH', `${BY_TOKEN}/submit`, 500)
    await respond('GET', BY_TOKEN, instance())
    expect(text()).toContain('Something went wrong submitting your response.')
    expect(send).not.toHaveBeenCalledWith({ type: 'submitted' })
  })
})
