import { BatteryTypeEditPage } from './edit.page'
import { BatteryTypesListPage } from './list.page'
import { NewBatteryTypePage } from './new.page'
import { makeBatteryType, makeType, paged } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

function typeIn(el: HTMLElement, selector: string) {
  return (value: string) => {
    const field = el.querySelector(selector) as HTMLInputElement
    field.value = value
    field.dispatchEvent(new Event('input'))
  }
}

function submitForm(el: HTMLElement) {
  el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
}

describe('BatteryTypesListPage', () => {
  it('shows the empty state', async () => {
    const { respond, text } = await renderPage(BatteryTypesListPage)
    await respond('GET', '/battery-types', paged([]))
    expect(text()).toContain('No battery types yet.')
  })

  it('lists types with survey counts, Edit and Deploy links', async () => {
    const { respond, text, button } = await renderPage(BatteryTypesListPage)
    await respond(
      'GET',
      '/battery-types',
      paged([makeBatteryType({ id: 'bt1', title: 'Intake', formTypeIds: ['a', 'b'] })]),
    )
    expect(text()).toContain('Intake')
    expect(text()).toContain('2')
    expect(button('Edit')[0].getAttribute('href')).toBe('/battery-types/bt1')
    expect(button('Deploy')[0].getAttribute('href')).toBe('/batteries/new?batteryTypeId=bt1')
  })

  it('deletes after confirmation and reloads', async () => {
    const { respond, button, settle, text } = await renderPage(BatteryTypesListPage)
    await respond('GET', '/battery-types', paged([makeBatteryType()]))
    button('Delete')[0].click()
    await settle()
    expect(text()).toContain('Delete Battery Type?')
    button('Delete').at(-1)!.click()
    await settle()
    await respond('DELETE', '/battery-types/bt1')
    await respond('GET', '/battery-types', paged([]))
    expect(text()).toContain('No battery types yet.')
  })
})

describe('NewBatteryTypePage', () => {
  it('disables Create until there is a title', async () => {
    const { button, fixture, settle } = await renderPage(NewBatteryTypePage)
    const create = button('Create & Add Surveys')[0] as HTMLButtonElement
    expect(create.disabled).toBe(true)
    typeIn(fixture.nativeElement, '#title')('Intake')
    await settle()
    expect(create.disabled).toBe(false)
  })

  it('creates an empty battery type and opens its edit page', async () => {
    const { fixture, settle, respond, navigate } = await renderPage(NewBatteryTypePage)
    const el = fixture.nativeElement as HTMLElement
    typeIn(el, '#title')('  Intake  ')
    typeIn(el, '#description')('  ')
    await settle()
    submitForm(el)
    await settle()
    const req = await respond('POST', '/battery-types', makeBatteryType({ id: 'new-bt' }))
    expect(req.body).toEqual({ title: 'Intake', formTypeIds: [] })
    expect(navigate).toHaveBeenCalledWith(['/battery-types', 'new-bt'])
  })

  it('cancels back to the list without saving', async () => {
    const { button, http, navigate } = await renderPage(NewBatteryTypePage)
    button('Cancel')[0].click()
    expect(navigate).toHaveBeenCalledWith(['/battery-types'])
    http.verify()
  })

  it('shows an error when creation fails', async () => {
    const { fixture, settle, respond, text, navigate } = await renderPage(NewBatteryTypePage)
    const el = fixture.nativeElement as HTMLElement
    typeIn(el, '#title')('Intake')
    await settle()
    submitForm(el)
    await settle()
    await respond('POST', '/battery-types', 500)
    expect(text()).toContain('Failed to create. Please try again.')
    expect(navigate).not.toHaveBeenCalled()
  })
})

describe('BatteryTypeEditPage', () => {
  const all = [
    makeType({ id: 'a', title: 'Alpha' }),
    makeType({ id: 'b', title: 'Beta' }),
    makeType({ id: 'c', title: 'Gamma', isPublic: false }),
  ]

  async function setup() {
    const page = await renderPage(BatteryTypeEditPage, { id: 'bt1' })
    await page.respond('GET', '/battery-types/bt1', makeBatteryType({ formTypeIds: ['a', 'b'] }))
    await page.respond('GET', '/form-types/options', all)
    const el = page.fixture.nativeElement as HTMLElement
    const rows = () =>
      [...el.querySelectorAll('.flex-1')]
        .map((s) => s.textContent?.trim())
        .filter((t) => t !== '' && t !== undefined && !t.startsWith('Add'))
    return { ...page, el, rows }
  }

  it('links to the change history of this battery type', async () => {
    const { button } = await setup()
    expect(button('History')[0].getAttribute('href')).toBe(
      '/history?entity=battery_type&entityId=bt1',
    )
  })

  it('shows not found when the fetch fails', async () => {
    const { respond, text, http } = await renderPage(BatteryTypeEditPage, { id: 'bt1' })
    await respond('GET', '/battery-types/bt1', 404)
    expect(text()).toContain('Battery type not found.')
    http.match(() => true)
  })

  it('lists the selected types in order and offers only the rest', async () => {
    const { rows, el } = await setup()
    expect(rows()).toEqual(['Alpha', 'Beta'])
    const options = [...el.querySelectorAll('#add-type-select option')].map((o) => o.textContent)
    expect(options).toEqual(['Add a survey…', 'Gamma'])
  })

  it('adds, reorders and removes, then saves the order', async () => {
    const { el, rows, button, settle, respond, navigate } = await setup()
    const select = el.querySelector('#add-type-select') as HTMLSelectElement
    select.value = 'c'
    select.dispatchEvent(new Event('change'))
    await settle()
    expect(rows()).toEqual(['Alpha', 'Beta', 'Gamma'])
    // One private form type makes the battery private.
    expect(el.querySelectorAll('app-private-badge')).toHaveLength(1)
    expect(el.textContent).toContain('A battery with a private form type is private')

    button('↑')[2].click()
    await settle()
    expect(rows()).toEqual(['Alpha', 'Gamma', 'Beta'])
    button('↓')[2].click()
    await settle()
    expect(rows()).toEqual(['Alpha', 'Gamma', 'Beta'])
    button('Remove')[0].click()
    await settle()
    expect(rows()).toEqual(['Gamma', 'Beta'])

    submitForm(el)
    await settle()
    const req = await respond('PATCH', '/battery-types/bt1', makeBatteryType())
    expect(req.body).toEqual({ title: 'Intake', description: '', formTypeIds: ['c', 'b'] })
    expect(navigate).toHaveBeenCalledWith(['/battery-types'])
  })

  it('cancels back to the list without saving', async () => {
    const { button, http, navigate } = await setup()
    button('Cancel')[0].click()
    expect(navigate).toHaveBeenCalledWith(['/battery-types'])
    http.verify()
  })

  it('shows an error when saving fails', async () => {
    const { el, settle, respond, text, navigate } = await setup()
    submitForm(el)
    await settle()
    await respond('PATCH', '/battery-types/bt1', 500)
    expect(text()).toContain('Failed to save. Please try again.')
    expect(navigate).not.toHaveBeenCalled()
  })
})
