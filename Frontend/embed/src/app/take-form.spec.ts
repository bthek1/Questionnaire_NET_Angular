import { HttpErrorResponse } from '@angular/common/http'
import { makeInstance, makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'
import { RecordedSurvey } from '@/survey/recorded-survey'
import type { Form } from '@/types'
import { NativeChannel } from './native'
import { TakeForm, isRefusal } from './take-form'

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

describe('isRefusal', () => {
  it('knows an answer of the server from a lost one, with and without the interceptor', () => {
    const answer = (status: number) => new HttpErrorResponse({ status })
    expect(isRefusal(answer(404))).toBe(true)
    expect(isRefusal(new Error('Not found', { cause: answer(404) }))).toBe(true)
    expect([0, 502].map((status) => isRefusal(answer(status)))).toEqual([false, false])
    expect(isRefusal(undefined)).toBe(false)
  })
})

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

  it('says when the server does not answer, and tries again', async () => {
    const { text, button, respond, settle } = await setup(503)
    expect(text()).toContain('The server does not answer.')
    expect(text()).not.toContain('Form not found.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', `${BY_TOKEN}/prior-answers`, { answers: {} })
    await respond('GET', BY_TOKEN, instance())
    expect(text()).toContain('Mood Check')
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

  const SAVED = { savedOnPhone: true }

  it('says that a form completed without the server is saved, and thanks once it was sent', async () => {
    const { survey, respond, text, settle, send, fixture } = await setup()
    survey()!.complete.emit({ mood: 4 })
    await settle()
    await respond('POST', COMMANDS)
    await respond('PATCH', `${BY_TOKEN}/submit`, SAVED)
    expect(text()).toContain('Saved on this phone')
    expect(text()).toContain('It will be sent when you are online.')
    expect(survey()).toBeUndefined()
    expect(send).not.toHaveBeenCalledWith({ type: 'submitted' })
    fixture.componentRef.setInput('state', 'sent')
    await settle()
    expect(text()).toContain('Thank you!')
  })

  it('as a battery slot opens the next form only after the saved one was sent', async () => {
    const { survey, respond, text, settle, send, fixture } = await setup(instance(), true)
    survey()!.complete.emit({ mood: 4 })
    await settle()
    await respond('POST', COMMANDS)
    await respond('PATCH', `${BY_TOKEN}/submit`, SAVED)
    expect(text()).toContain('Then the next form opens.')
    expect(send).not.toHaveBeenCalledWith({ type: 'submitted' })
    fixture.componentRef.setInput('state', 'sent')
    await settle()
    expect(send.mock.calls.filter(([m]) => m.type === 'submitted')).toHaveLength(1)
  })

  it('opens a waiting form as saved without asking for it', async () => {
    vi.spyOn(NativeChannel.prototype, 'send').mockImplementation(() => undefined)
    const link = { tenant: 'org', token: 'tok' }
    const page = await renderPage(TakeForm, { link, state: 'saved' }, [RecordedSurvey])
    expect(page.text()).toContain('Saved on this phone')
    page.http.expectNone(() => true)
  })

  it('asks to complete a form again that others changed', async () => {
    const { text, settle, fixture } = await setup()
    expect(text()).not.toContain('complete it again')
    fixture.componentRef.setInput('state', 'review')
    await settle()
    expect(text().replace(/\s+/g, ' ')).toContain('Check the answers and complete it again.')
  })
})
