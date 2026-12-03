import { NewQuestionnairePage } from './new.page'
import { makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const types = [makeType({ id: 'tA', title: 'Alpha' }), makeType({ id: 'tB', title: 'Beta' })]

async function setup(inputs: Record<string, unknown> = {}) {
  const page = await renderPage(NewQuestionnairePage, inputs)
  await page.respond('GET', '/questionnaire-types/', types)
  const el = page.fixture.nativeElement as HTMLElement
  const select = el.querySelector('select') as HTMLSelectElement
  const submit = () => {
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
    return page.settle()
  }
  return { ...page, el, select, submit }
}

describe('NewQuestionnairePage', () => {
  it('lists the types to deploy from', async () => {
    const { text, select } = await setup()
    expect(text()).toContain('New Deployment')
    expect([...select.options].map((o) => o.text)).toEqual(['Select a type…', 'Alpha', 'Beta'])
  })

  it('requires a type and sends no request without one', async () => {
    const { submit, text, http } = await setup()
    await submit()
    expect(text()).toContain('Please select a questionnaire type.')
    http.verify()
  })

  it('preselects the type from the typeId search param', async () => {
    const { select } = await setup({ typeId: 'tB' })
    expect(select.value).toBe('tB')
  })

  it('creates with the trimmed name and returns to the list', async () => {
    const { select, el, submit, respond, navigate, settle } = await setup()
    select.value = 'tA'
    select.dispatchEvent(new Event('change'))
    const name = el.querySelector('#name') as HTMLInputElement
    name.value = '  Ada  '
    name.dispatchEvent(new Event('input'))
    await settle()
    await submit()
    const req = await respond('POST', '/questionnaires/', { id: 'new' })
    expect(req.body).toEqual({ questionnaireTypeId: 'tA', name: 'Ada' })
    expect(navigate).toHaveBeenCalledWith(['/questionnaires'])
  })

  it('omits a blank name', async () => {
    const { submit, respond } = await setup({ typeId: 'tA' })
    await submit()
    const req = await respond('POST', '/questionnaires/', { id: 'new' })
    expect(req.body).toEqual({ questionnaireTypeId: 'tA' })
  })

  it('shows Creating while pending and an error when creation fails', async () => {
    const { submit, respond, text, navigate } = await setup({ typeId: 'tA' })
    await submit()
    expect(text()).toContain('Creating…')
    await respond('POST', '/questionnaires/', 500)
    expect(text()).toContain('Failed to create. Please try again.')
    expect(navigate).not.toHaveBeenCalled()
  })
})
