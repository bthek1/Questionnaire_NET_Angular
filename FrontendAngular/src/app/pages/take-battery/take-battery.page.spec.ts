import { SlotSurvey, TakeBatteryPage } from './take-battery.page'
import { makeBattery, makeInstance, makeSlot, makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const BATTERY = '/batteries/by-token/battery-token/'
const slotA = makeSlot({ order: 0, shareToken: 'tok-a', questionnaireTypeName: 'Alpha' })
const slotB = makeSlot({ order: 1, shareToken: 'tok-b', questionnaireTypeName: 'Beta' })
const done = { submittedAt: '2026-01-03T00:00:00Z' }

function instanceFor(token: string, title: string) {
  return makeInstance({ shareToken: token, questionnaireType: makeType({ title, questionnaireJson: { title } }) })
}

async function setup(battery: unknown) {
  const page = await renderPage(TakeBatteryPage, { shareToken: 'battery-token' }, [SlotSurvey])
  await page.respond('GET', BATTERY, battery)
  return page
}

describe('TakeBatteryPage', () => {
  it('shows the loading state', async () => {
    const { text, http } = await renderPage(TakeBatteryPage, { shareToken: 'battery-token' }, [SlotSurvey])
    expect(text()).toContain('Loading battery…')
    http.match(() => true)
  })

  it('shows not found for an unknown token', async () => {
    const { text } = await setup(404)
    expect(text()).toContain('Battery not found.')
  })

  it('shows All done when every slot is submitted', async () => {
    const { text, survey } = await setup(
      makeBattery({ questionnaires: [makeSlot({ ...slotA, ...done })] }),
    )
    expect(text()).toContain('All done!')
    expect(survey()).toBeUndefined()
  })

  it('shows progress and the first unsubmitted slot in order', async () => {
    // Out of order on purpose: the page sorts by `order`.
    const { text, respond, survey } = await setup(
      makeBattery({ questionnaires: [slotB, makeSlot({ ...slotA, ...done })] }),
    )
    expect(text()).toContain('Survey 2 of 2')
    expect(text()).toContain('Beta')
    expect(text()).toContain('Loading survey…')
    await respond('GET', '/questionnaires/by-token/tok-b/', instanceFor('tok-b', 'Beta survey'))
    expect(survey()?.surveyJson()).toEqual({ title: 'Beta survey' })
  })

  it('submits a slot, shows Submitting, then moves to the next slot', async () => {
    const { respond, survey, settle, text } = await setup(makeBattery({ questionnaires: [slotA, slotB] }))
    await respond('GET', '/questionnaires/by-token/tok-a/', instanceFor('tok-a', 'Alpha survey'))
    survey()!.complete.emit({ q: 1 })
    await settle()
    expect(text()).toContain('Submitting…')
    const req = await respond('PATCH', '/questionnaires/by-token/tok-a/submit/', makeInstance())
    expect(req.body).toEqual({ answers: { q: 1 }, metrics: {} })

    await respond('GET', BATTERY, makeBattery({ questionnaires: [{ ...slotA, ...done }, slotB] }))
    expect(text()).toContain('Survey 2 of 2')
    // The keyed slot component is new, so it loads the next questionnaire fresh.
    await respond('GET', '/questionnaires/by-token/tok-b/', instanceFor('tok-b', 'Beta survey'))
    expect(survey()?.surveyJson()).toEqual({ title: 'Beta survey' })
  })

  it('refreshes after the last slot and shows All done instead of leaving the page', async () => {
    const { respond, survey, settle, text, navigate, navigateByUrl } = await setup(
      makeBattery({ questionnaires: [slotA] }),
    )
    await respond('GET', '/questionnaires/by-token/tok-a/', instanceFor('tok-a', 'Alpha survey'))
    survey()!.complete.emit({ q: 1 })
    await settle()
    await respond('PATCH', '/questionnaires/by-token/tok-a/submit/', makeInstance())
    await respond('GET', BATTERY, makeBattery({ questionnaires: [{ ...slotA, ...done }] }))
    expect(text()).toContain('All done!')
    expect(navigate).not.toHaveBeenCalled()
    expect(navigateByUrl).not.toHaveBeenCalled()
  })

  it('stays on the slot when submitting fails', async () => {
    const { respond, survey, settle, http } = await setup(makeBattery({ questionnaires: [slotA] }))
    await respond('GET', '/questionnaires/by-token/tok-a/', instanceFor('tok-a', 'Alpha survey'))
    survey()!.complete.emit({ q: 1 })
    await settle()
    await respond('PATCH', '/questionnaires/by-token/tok-a/submit/', 500)
    expect(survey()).toBeDefined()
    http.verify()
  })
})
