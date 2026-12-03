import { BuilderPage } from './builder.page'
import { TypeEditor } from '@/builder/type-editor'
import { makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const URL = '/questionnaire-types/t1/'

// Properties the visual editor does not know about, at every level.
const json = {
  title: 'Mood Check',
  x_root: { keep: [1, 2, { deep: true }] },
  pages: [
    {
      name: 'p1',
      x_page: 'page-level',
      elements: [
        { type: 'text', name: 'q1', title: 'Old title', x_question: { a: null } },
        { type: 'matrix', name: 'grid', columns: ['a'], rows: ['r'] },
      ],
    },
  ],
  calculatedValues: [{ name: 'score', expression: '{q1}' }],
}

async function setup(questionnaireJson: object = json) {
  const page = await renderPage(BuilderPage, { id: 't1' }, [TypeEditor])
  await page.respond('GET', URL, makeType({ id: 't1', questionnaireJson }))
  const el = page.fixture.nativeElement as HTMLElement
  const byTestId = <E extends HTMLElement>(id: string) =>
    el.querySelector(`[data-testid="${id}"]`) as E
  const input = async (target: HTMLInputElement | HTMLTextAreaElement, value: string) => {
    target.value = value
    target.dispatchEvent(new Event('input'))
    await page.settle()
  }
  return { ...page, el, byTestId, input }
}

describe('BuilderPage', () => {
  it('shows the type title and its questions in visual mode', async () => {
    const { text, byTestId } = await setup()
    expect(text()).toContain('Mood Check')
    expect(byTestId('element-expand-btn-0').textContent).toContain('Old title')
    expect(byTestId('unknown-props-badge')).not.toBeNull()
  })

  it('keeps unknown properties when a visual edit is saved', async () => {
    const { byTestId, input, settle, button, respond } = await setup()
    byTestId('element-expand-btn-0').click()
    await settle()
    await input(byTestId<HTMLInputElement>('element-title-input-0'), 'New title')
    button('Save').at(-1)!.click()
    await settle()
    const req = await respond('PATCH', URL, makeType())
    const expected = structuredClone(json)
    expected.pages[0].elements[0].title = 'New title'
    expect(JSON.stringify(req.body.questionnaireJson)).toBe(JSON.stringify(expected))
    await respond('GET', URL, makeType({ id: 't1', questionnaireJson: expected }))
  })

  it('marks complex question types for JSON mode', async () => {
    const { byTestId, settle } = await setup()
    byTestId('element-expand-btn-1').click()
    await settle()
    expect(byTestId('complex-type-badge-1')).not.toBeNull()
  })

  it('blocks Save on invalid JSON and saves valid JSON with Ctrl+S', async () => {
    const { button, byTestId, input, settle, text, respond } = await setup()
    button('JSON')[0].click()
    await settle()
    const area = byTestId<HTMLTextAreaElement>('json-textarea')
    expect(JSON.parse(area.value)).toEqual(json)
    await input(area, '{ broken')
    expect(text()).toContain('Invalid JSON')
    expect((button('Save').at(-1) as HTMLButtonElement).disabled).toBe(true)

    await input(area, '{"pages": []}')
    window.dispatchEvent(new KeyboardEvent('keydown', { key: 's', ctrlKey: true }))
    await settle()
    const req = await respond('PATCH', URL, makeType())
    expect(req.body).toEqual({ questionnaireJson: { pages: [] } })
    await respond('GET', URL, makeType({ id: 't1', questionnaireJson: { pages: [] } }))
    expect(text()).toContain('Saved successfully.')
  })

  it('renames the type', async () => {
    const { button, settle, el, input, respond, text } = await setup()
    button('Rename')[0].click()
    await settle()
    const rename = el.querySelector('form input') as HTMLInputElement
    expect(rename.value).toBe('Mood Check')
    await input(rename, 'Renamed')
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
    await settle()
    const req = await respond('PATCH', URL, makeType({ title: 'Renamed' }))
    expect(req.body).toEqual({ title: 'Renamed' })
    await respond('GET', URL, makeType({ id: 't1', title: 'Renamed', questionnaireJson: json }))
    expect(el.querySelector('h1')!.textContent).toBe('Renamed')
    expect(text()).not.toContain('Cancel')
  })
})
