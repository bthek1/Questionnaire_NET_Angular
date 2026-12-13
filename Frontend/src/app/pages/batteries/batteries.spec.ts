import { BatteryDetailPage } from './detail.page'
import { BatteriesListPage } from './list.page'
import { NewBatteryPage } from './new.page'
import { makeBattery, makeSlot, paged } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

describe('BatteriesListPage', () => {
  it('shows the empty state', async () => {
    const { respond, text } = await renderPage(BatteriesListPage, {}, [], true)
    await respond('GET', '/batteries', paged([]))
    expect(text()).toContain('No batteries yet.')
  })

  it('lists batteries with Complete, In progress and Pending badges and a View link', async () => {
    const { respond, text, button, fixture } = await renderPage(BatteriesListPage, {}, [], true)
    await respond(
      'GET',
      '/batteries',
      paged([
        makeBattery({ id: 'b1', name: 'Cohort A', isComplete: true }),
        makeBattery({ id: 'b2', name: '', isComplete: false }),
        makeBattery({
          id: 'b3',
          isComplete: false,
          forms: [makeSlot({ startedAt: '2026-01-02T12:00:00Z' })],
        }),
      ]),
    )
    expect(text()).toContain('Cohort A')
    expect(text()).toContain('—')
    const badges = [...(fixture.nativeElement as HTMLElement).querySelectorAll('app-status-badge')]
    expect(badges.map((el) => el.textContent?.trim())).toEqual([
      'Complete',
      'Pending',
      'In progress',
    ])
    expect(button('View')[0].getAttribute('href')).toBe('/batteries/b1')
  })

  it('filters by status, with Complete for submitted, and says when nothing matches', async () => {
    const { respond, settle, text, button, fixture } = await renderPage(
      BatteriesListPage,
      {},
      [],
      true,
    )
    await respond('GET', '/batteries', paged([makeBattery()]))
    const status = (fixture.nativeElement as HTMLElement).querySelector<HTMLSelectElement>(
      'select[aria-label=Status]',
    )!
    expect([...status.options].map((o) => o.text.trim())).toEqual([
      'Any status',
      'Pending',
      'In progress',
      'Complete',
    ])
    status.value = 'submitted'
    status.dispatchEvent(new Event('change'))
    await settle()
    await respond('GET', '/batteries?status=submitted', paged([]))
    expect(text()).toContain('Nothing matches these filters.')
    button('Clear filters')[0].click()
    await settle()
    await respond('GET', '/batteries', 500)
    expect(text()).toContain('Could not load the batteries.')
  })

  it('deletes after confirmation and reloads', async () => {
    const { respond, button, settle, text } = await renderPage(BatteriesListPage, {}, [], true)
    await respond('GET', '/batteries', paged([makeBattery()]))
    button('Delete')[0].click()
    await settle()
    expect(text()).toContain('Delete Battery?')
    button('Delete').at(-1)!.click()
    await settle()
    await respond('DELETE', '/batteries/b1')
    await respond('GET', '/batteries', paged([]))
    expect(text()).toContain('No batteries yet.')
  })
})

describe('BatteriesListPage access', () => {
  it('marks only the private batteries of the owner', async () => {
    const { fixture, respond } = await renderPage(BatteriesListPage, {}, [], true)
    const list = [makeBattery(), makeBattery({ id: 'b2', isPublic: false })]
    await respond('GET', '/batteries', paged(list))
    const rows = [...(fixture.nativeElement as HTMLElement).querySelectorAll('tbody tr')]
    expect(rows.map((r) => !!r.querySelector('app-private-badge'))).toEqual([false, true])
  })
})

describe('NewBatteryPage', () => {
  const types = [
    { id: 'bt1', title: 'Intake', isPublic: true },
    { id: 'bt2', title: 'Exit', isPublic: false },
  ]
  const theirs = { id: 'btX', title: 'Census', isPublic: true }

  async function setup(inputs: Record<string, unknown> = {}) {
    const page = await renderPage(NewBatteryPage, inputs)
    await page.respond('GET', '/battery-types/options?mine=true', types)
    await page.respond('GET', '/battery-types/options', [...types, theirs])
    const el = page.fixture.nativeElement as HTMLElement
    const select = el.querySelector('#battery-type') as HTMLSelectElement
    const submit = () => {
      el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
      return page.settle()
    }
    return { ...page, el, select, submit }
  }

  it('disables Deploy until a type is selected', async () => {
    const { button, select, settle } = await setup()
    const deploy = button('Deploy')[0] as HTMLButtonElement
    expect(deploy.disabled).toBe(true)
    select.value = 'bt2'
    select.dispatchEvent(new Event('input'))
    await settle()
    expect(deploy.disabled).toBe(false)
  })

  it('preselects the type from the batteryTypeId search param', async () => {
    const { select } = await setup({ batteryTypeId: 'bt2' })
    expect(select.value).toBe('bt2')
  })

  it('deploys with the trimmed name and opens the battery', async () => {
    const { el, submit, settle, respond, navigate } = await setup({ batteryTypeId: 'bt1' })
    const name = el.querySelector('#name') as HTMLInputElement
    name.value = ' Cohort A '
    name.dispatchEvent(new Event('input'))
    await settle()
    await submit()
    const req = await respond('POST', '/batteries', makeBattery({ id: 'new-b' }))
    expect(req.body).toEqual({ batteryTypeId: 'bt1', name: 'Cohort A' })
    expect(navigate).toHaveBeenCalledWith(['/batteries', 'new-b'])
  })

  it('says who can open a private battery', async () => {
    const { text } = await setup({ batteryTypeId: 'bt2' })
    expect(text()).toContain('Only signed-in users of your organisation can open it')
    expect(text()).not.toContain('Anyone can')
  })

  it('opens a battery of another organisation, because the own list does not hold it', async () => {
    const { submit, respond, navigate, text } = await setup({ batteryTypeId: 'btX' })
    expect(text()).toContain('This type belongs to another organisation')
    await submit()
    await respond('POST', '/batteries', makeBattery({ id: 'new-b', shareToken: 'tok' }))
    expect(navigate).toHaveBeenCalledWith(['/take-battery', 'tok'])
    localStorage.removeItem('createdInstances')
  })

  it('cancels back to the list without saving', async () => {
    const { button, http, navigate } = await setup({ batteryTypeId: 'bt1' })
    button('Cancel')[0].click()
    expect(navigate).toHaveBeenCalledWith(['/batteries'])
    http.verify()
  })

  it('shows an error when deploying fails', async () => {
    const { submit, respond, text, navigate } = await setup({ batteryTypeId: 'bt1' })
    await submit()
    expect(text()).toContain('Deploying…')
    await respond('POST', '/batteries', 500)
    expect(text()).toContain('Failed to deploy. Please try again.')
    expect(navigate).not.toHaveBeenCalled()
  })
})

describe('BatteryDetailPage', () => {
  it('shows not found when the fetch fails', async () => {
    const { respond, text } = await renderPage(BatteryDetailPage, { id: 'b1' })
    await respond('GET', '/batteries/b1', 404)
    expect(text()).toContain('Battery not found.')
  })

  it('shows the share link and one row per slot, with Results only when submitted', async () => {
    const { respond, text, button, fixture } = await renderPage(BatteryDetailPage, { id: 'b1' })
    await respond(
      'GET',
      '/batteries/b1',
      makeBattery({
        name: 'Cohort A',
        forms: [
          makeSlot({
            order: 0,
            formId: 'q1',
            formTypeName: 'Alpha',
            submittedAt: '2026-01-03T00:00:00Z',
          }),
          makeSlot({ order: 1, formId: 'q2', formTypeName: 'Beta' }),
          makeSlot({
            order: 2,
            formId: 'q3',
            formTypeName: 'Gamma',
            startedAt: '2026-01-02T12:00:00Z',
          }),
        ],
      }),
    )
    const badges = [...(fixture.nativeElement as HTMLElement).querySelectorAll('app-status-badge')]
    expect(badges.map((el) => el.textContent?.trim())).toEqual([
      'In progress',
      'Submitted',
      'Pending',
      'In progress',
    ])
    expect(text()).toContain('Cohort A')
    expect(text()).toContain('Type: Intake')
    expect(text()).toContain(`${window.location.origin}/take-battery/battery-token`)
    expect(text()).toContain('Alpha')
    expect(text()).toContain('Beta')
    const results = button('Results')
    expect(results).toHaveLength(1)
    expect(results[0].getAttribute('href')).toBe('/forms/q1/results')
  })

  it('says that the link of a private battery works only for the organisation', async () => {
    const { respond, text } = await renderPage(BatteryDetailPage, { id: 'b1' })
    await respond('GET', '/batteries/b1', makeBattery({ isPublic: false }))
    expect(text()).toContain('this link works only for')
  })

  it('falls back to the type name when the battery has no name', async () => {
    const { respond, fixture } = await renderPage(BatteryDetailPage, { id: 'b1' })
    await respond('GET', '/batteries/b1', makeBattery({ name: '' }))
    expect((fixture.nativeElement as HTMLElement).querySelector('h1')!.textContent).toBe('Intake')
  })
})
