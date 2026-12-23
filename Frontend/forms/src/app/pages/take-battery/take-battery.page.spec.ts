import { SlotSurvey } from './slot-survey'
import { TakeBatteryPage } from './take-battery.page'
import { makeBattery, makeInstance, makeSlot, makeType } from '@/testing/fixtures'
import { RecordedSurvey } from '@/survey/recorded-survey'
import { renderPage } from '@/testing/page'

const BATTERY = '/tenants/org/batteries/by-token/battery-token'
const slotA = makeSlot({ order: 0, shareToken: 'tok-a', formTypeName: 'Alpha' })
const slotB = makeSlot({ order: 1, shareToken: 'tok-b', formTypeName: 'Beta' })
const done = { submittedAt: '2026-01-03T00:00:00Z' }

function instanceFor(token: string, title: string) {
  return makeInstance({ shareToken: token, formType: makeType({ title, formJson: { title } }) })
}

async function setup(battery: unknown) {
  const page = await renderPage(TakeBatteryPage, { tenant: 'org', token: 'battery-token' }, [
    SlotSurvey,
    RecordedSurvey,
  ])
  await page.respond('GET', BATTERY, battery)
  /** Loads a slot's form, then its stored log. */
  const loadSlot = async (token: string, title: string) => {
    await page.respond('GET', `/tenants/org/forms/by-token/${token}`, instanceFor(token, title))
    await page.respond('GET', `/tenants/org/forms/by-token/${token}/commands`, [])
    // The real renderer reports ready before any answer; RecordedSurvey starts the log then.
    page.survey()?.ready.emit({ data: {}, pageNo: 0 })
    await page.settle()
  }
  return { ...page, loadSlot }
}

describe('TakeBatteryPage', () => {
  it('shows the loading state', async () => {
    const { text, http } = await renderPage(
      TakeBatteryPage,
      { tenant: 'org', token: 'battery-token' },
      [SlotSurvey, RecordedSurvey],
    )
    expect(text()).toContain('Loading battery…')
    http.match(() => true)
  })

  it('shows not found for an unknown token', async () => {
    const { text } = await setup(404)
    expect(text()).toContain('Battery not found.')
    expect(text()).toContain('is private')
  })

  it('shows All done when every slot is submitted', async () => {
    const { text, survey } = await setup(makeBattery({ forms: [makeSlot({ ...slotA, ...done })] }))
    expect(text()).toContain('All done!')
    expect(survey()).toBeUndefined()
  })

  it('shows progress and the first unsubmitted slot in order', async () => {
    // Out of order on purpose: the page sorts by `order`.
    const { text, loadSlot, survey } = await setup(
      makeBattery({ forms: [slotB, makeSlot({ ...slotA, ...done })] }),
    )
    expect(text()).toContain('Survey 2 of 2')
    expect(text()).toContain('Beta')
    expect(text()).toContain('Loading survey…')
    await loadSlot('tok-b', 'Beta survey')
    expect(survey()?.surveyJson()).toEqual({ title: 'Beta survey' })
  })

  it('submits a slot, shows Submitting, then moves to the next slot', async () => {
    const { respond, survey, settle, text, loadSlot } = await setup(
      makeBattery({ forms: [slotA, slotB] }),
    )
    await loadSlot('tok-a', 'Alpha survey')
    survey()!.complete.emit({ q: 1 })
    await settle()
    // The slot's log goes first, to its own form.
    await respond('POST', '/tenants/org/forms/by-token/tok-a/commands')
    expect(text()).toContain('Submitting…')
    const req = await respond('PATCH', '/tenants/org/forms/by-token/tok-a/submit', makeInstance())
    expect(req.body).toEqual({ answers: { q: 1 }, metrics: {} })

    await respond('GET', BATTERY, makeBattery({ forms: [{ ...slotA, ...done }, slotB] }))
    expect(text()).toContain('Survey 2 of 2')
    // The keyed slot component is new, so it loads the next form and its log fresh.
    await loadSlot('tok-b', 'Beta survey')
    expect(survey()?.surveyJson()).toEqual({ title: 'Beta survey' })
  })

  it('submits the metrics of a slot with its answers', async () => {
    const { respond, survey, settle } = await setup(makeBattery({ forms: [slotA] }))
    const formJson = { calculatedValues: [{ name: 'mood_score', expression: '{mood} * 2' }] }
    const form = makeInstance({ shareToken: 'tok-a', formType: makeType({ formJson }) })
    await respond('GET', '/tenants/org/forms/by-token/tok-a', form)
    await respond('GET', '/tenants/org/forms/by-token/tok-a/commands', [])
    survey()?.ready.emit({ data: {}, pageNo: 0 })
    await settle()
    survey()!.complete.emit({ mood: 4 })
    await settle()
    await respond('POST', '/tenants/org/forms/by-token/tok-a/commands')
    const req = await respond('PATCH', '/tenants/org/forms/by-token/tok-a/submit', form)
    expect(req.body).toEqual({ answers: { mood: 4 }, metrics: { mood_score: 8 } })
    await respond('GET', BATTERY, makeBattery({ forms: [{ ...slotA, ...done }] }))
  })

  it('refreshes after the last slot and shows All done instead of leaving the page', async () => {
    const { respond, survey, settle, text, navigate, navigateByUrl, loadSlot } = await setup(
      makeBattery({ forms: [slotA] }),
    )
    await loadSlot('tok-a', 'Alpha survey')
    survey()!.complete.emit({ q: 1 })
    await settle()
    await respond('POST', '/tenants/org/forms/by-token/tok-a/commands')
    await respond('PATCH', '/tenants/org/forms/by-token/tok-a/submit', makeInstance())
    await respond('GET', BATTERY, makeBattery({ forms: [{ ...slotA, ...done }] }))
    expect(text()).toContain('All done!')
    expect(navigate).not.toHaveBeenCalled()
    expect(navigateByUrl).not.toHaveBeenCalled()
  })

  it('stays on the slot when submitting fails', async () => {
    const { respond, survey, settle, http, loadSlot } = await setup(makeBattery({ forms: [slotA] }))
    await loadSlot('tok-a', 'Alpha survey')
    survey()!.complete.emit({ q: 1 })
    await settle()
    await respond('POST', '/tenants/org/forms/by-token/tok-a/commands')
    await respond('PATCH', '/tenants/org/forms/by-token/tok-a/submit', 500)
    // The survey comes back and resumes from the stored log.
    await respond('GET', '/tenants/org/forms/by-token/tok-a/commands', [])
    expect(survey()).toBeDefined()
    http.verify()
  })
})
