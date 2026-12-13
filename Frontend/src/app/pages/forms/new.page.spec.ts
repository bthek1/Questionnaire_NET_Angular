import { NewFormPage } from './new.page'
import { makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const types = [
  makeType({ id: 'tA', title: 'Alpha' }),
  makeType({ id: 'tB', title: 'Beta' }),
  makeType({ id: 'tP', title: 'Intern', isPublic: false }),
]

async function setup(inputs: Record<string, unknown> = {}) {
  const page = await renderPage(NewFormPage, inputs)
  await page.respond('GET', '/form-types/options', types)
  const el = page.fixture.nativeElement as HTMLElement
  const select = el.querySelector('select') as HTMLSelectElement
  const submit = () => {
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
    return page.settle()
  }
  return { ...page, el, select, submit }
}

describe('NewFormPage', () => {
  it('lists the types to deploy from', async () => {
    const { text, select } = await setup()
    expect(text()).toContain('New Deployment')
    expect([...select.options].map((o) => o.text)).toEqual([
      'Select a type…',
      'Alpha',
      'Beta',
      'Intern (private)',
    ])
  })

  it('requires a type and sends no request without one', async () => {
    const { submit, text, http } = await setup()
    await submit()
    expect(text()).toContain('Please select a form type.')
    http.verify()
  })

  it('preselects the type from the typeId search param', async () => {
    const { select } = await setup({ typeId: 'tB' })
    expect(select.value).toBe('tB')
  })

  it('creates with the trimmed name and returns to the list', async () => {
    const { select, el, submit, respond, navigate, settle } = await setup()
    select.value = 'tA'
    select.dispatchEvent(new Event('input'))
    const name = el.querySelector('#name') as HTMLInputElement
    name.value = '  Ada  '
    name.dispatchEvent(new Event('input'))
    await settle()
    await submit()
    const req = await respond('POST', '/forms', { id: 'new' })
    expect(req.body).toEqual({ formTypeId: 'tA', name: 'Ada' })
    expect(navigate).toHaveBeenCalledWith(['/forms'])
  })

  it('cancels back to the list without saving', async () => {
    const { button, http, navigate } = await setup({ typeId: 'tA' })
    button('Cancel')[0].click()
    expect(navigate).toHaveBeenCalledWith(['/forms'])
    http.verify()
  })

  it('omits a blank name', async () => {
    const { submit, respond } = await setup({ typeId: 'tA' })
    await submit()
    const req = await respond('POST', '/forms', { id: 'new' })
    expect(req.body).toEqual({ formTypeId: 'tA' })
  })

  it('says who can see the form and its answers', async () => {
    const { text } = await setup()
    expect(text()).toContain('Anyone can see this name')
    expect(text()).toContain('Anyone can open this form and change its answers')
  })

  it('says that only the organisation can open a form of a private type', async () => {
    const { text } = await setup({ typeId: 'tP' })
    expect(text()).toContain('Only signed-in users of your organisation can open the form')
    expect(text()).not.toContain('Anyone can')
  })

  it('shows Creating while pending and an error when creation fails', async () => {
    const { submit, respond, text, navigate } = await setup({ typeId: 'tA' })
    await submit()
    expect(text()).toContain('Creating…')
    await respond('POST', '/forms', 500)
    expect(text()).toContain('Failed to create. Please try again.')
    expect(navigate).not.toHaveBeenCalled()
  })
})
