import { FormTypesListPage } from './list.page'
import { makeType, paged } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const alpha = makeType({ id: 'a1', title: 'Alpha' })
const beta = makeType({ id: 'b2', title: 'Beta' })

describe('FormTypesListPage', () => {
  it('shows a skeleton while loading', async () => {
    const { fixture, http } = await renderPage(FormTypesListPage)
    expect((fixture.nativeElement as HTMLElement).querySelector('app-skeleton')).not.toBeNull()
    http.match(() => true)
  })

  it('shows the empty state', async () => {
    const { respond, text } = await renderPage(FormTypesListPage)
    await respond('GET', '/form-types', paged([]))
    expect(text()).toContain('No forms yet.')
  })

  it('searches by title, without a status filter, and reports a failure', async () => {
    const { fixture, respond, settle, text } = await renderPage(FormTypesListPage)
    await respond('GET', '/form-types', paged([alpha, beta]))
    const root = fixture.nativeElement as HTMLElement
    expect(root.querySelector('select[aria-label=Status]')).toBeNull()
    const order = root.querySelector<HTMLSelectElement>('select[aria-label=Order]')!
    order.value = 'title'
    order.dispatchEvent(new Event('change'))
    await settle()
    await respond('GET', '/form-types?sort=title', 500)
    expect(text()).toContain('Could not load the form types.')
    expect(text()).not.toContain('No forms yet.')
  })

  it('lists types with an Edit link to the builder', async () => {
    const { respond, text, button } = await renderPage(FormTypesListPage)
    await respond('GET', '/form-types', paged([alpha, beta]))
    expect(text()).toContain('Alpha')
    expect(text()).toContain('Beta')
    expect(button('Edit').map((a) => a.getAttribute('href'))).toEqual([
      '/form-types/a1/json',
      '/form-types/b2/json',
    ])
  })

  it('marks the private types', async () => {
    const { fixture, respond } = await renderPage(FormTypesListPage)
    await respond('GET', '/form-types', paged([alpha, { ...beta, isPublic: false }]))
    const rows = [...(fixture.nativeElement as HTMLElement).querySelectorAll('tbody tr')]
    expect(rows.map((r) => !!r.querySelector('app-private-badge'))).toEqual([false, true])
  })

  it('cancels a delete without a request', async () => {
    const { respond, button, settle, text, http } = await renderPage(FormTypesListPage)
    await respond('GET', '/form-types', paged([alpha]))
    button('Delete')[0].click()
    await settle()
    expect(text()).toContain('Delete form?')
    button('Cancel')[0].click()
    await settle()
    expect(text()).not.toContain('Delete form?')
    http.verify()
  })

  it('deletes after confirmation and reloads', async () => {
    const { respond, button, settle, text } = await renderPage(FormTypesListPage)
    await respond('GET', '/form-types', paged([alpha, beta]))
    button('Delete')[0].click()
    await settle()
    button('Delete').at(-1)!.click()
    await settle()
    await respond('DELETE', '/form-types/a1')
    await respond('GET', '/form-types', paged([beta]))
    expect(text()).not.toContain('Alpha')
  })
})
