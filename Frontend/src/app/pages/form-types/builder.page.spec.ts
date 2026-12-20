import { TestBed } from '@angular/core/testing'
import { BuilderPage } from './builder.page'
import { TypeEditor } from '@/builder/type-editor'
import { makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const URL = '/form-types/t1'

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

async function setup(formJson: Record<string, unknown> = json) {
  const page = await renderPage(BuilderPage, { id: 't1' }, [TypeEditor])
  await page.respond('GET', URL, makeType({ id: 't1', formJson }))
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

  it('links to the change history of this type', async () => {
    const { button } = await setup()
    expect(button('History')[0].getAttribute('href')).toBe('/history?entity=form_type&entityId=t1')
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
    expect(JSON.stringify(req.body.formJson)).toBe(JSON.stringify(expected))
    await respond('GET', URL, makeType({ id: 't1', formJson: expected }))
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
    expect(req.body).toEqual({ formJson: { pages: [] } })
    await respond('GET', URL, makeType({ id: 't1', formJson: { pages: [] } }))
    expect(text()).toContain('Saved successfully.')
  })

  it('keeps the edit and does not report success when a save fails', async () => {
    const { button, byTestId, input, settle, respond, text } = await setup()
    button('JSON')[0].click()
    await settle()
    const area = byTestId<HTMLTextAreaElement>('json-textarea')
    await input(area, '{"pages": []}')
    button('Save').at(-1)!.click()
    await settle()
    await respond('PATCH', URL, 500)
    expect(text()).not.toContain('Saved successfully.')
    expect(area.value).toBe('{"pages": []}')
  })

  it('does not send broken JSON on Ctrl+S', async () => {
    const { button, byTestId, input, settle, http } = await setup()
    button('JSON')[0].click()
    await settle()
    await input(byTestId<HTMLTextAreaElement>('json-textarea'), '{ broken')
    window.dispatchEvent(new KeyboardEvent('keydown', { key: 's', ctrlKey: true }))
    await settle()
    http.verify()
  })

  describe('preview theme', () => {
    afterEach(() => {
      vi.restoreAllMocks()
      localStorage.removeItem('surveyPreviewTheme')
    })

    async function pickSharp() {
      const page = await setup()
      const select = page.byTestId<HTMLSelectElement>('preview-theme-select')
      const initial = select.value
      select.value = 'Sharp'
      select.dispatchEvent(new Event('change'))
      await page.settle()
      return { initial, applied: page.survey()!.theme() }
    }

    it('is applied and remembered', async () => {
      const picked = await pickSharp()
      expect(picked.initial).not.toBe('Sharp')
      expect(picked.applied).toBe('Sharp')
      TestBed.resetTestingModule()
      expect((await pickSharp()).initial).toBe('Sharp')
    })

    it('still applies when the browser blocks storage', async () => {
      const blocked = () => {
        throw new Error('blocked')
      }
      vi.spyOn(Storage.prototype, 'getItem').mockImplementation(blocked)
      vi.spyOn(Storage.prototype, 'setItem').mockImplementation(blocked)
      expect((await pickSharp()).applied).toBe('Sharp')
    })
  })

  it('never sends a blank title, and Cancel restores the old one', async () => {
    const { button, settle, el, input, http } = await setup()
    button('Rename')[0].click()
    await settle()
    await input(el.querySelector('form input') as HTMLInputElement, '   ')
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
    await settle()
    http.verify()
    button('Cancel')[0].click()
    await settle()
    expect(el.querySelector('h1')!.textContent).toBe('Mood Check')
  })

  it('switches the access at once, without the JSON or losing an edit', async () => {
    const { byTestId, settle, el, input, respond, text } = await setup()
    byTestId('element-expand-btn-0').click()
    await settle()
    await input(byTestId<HTMLInputElement>('element-title-input-0'), 'Unsaved')
    const access = el.querySelector('#access') as HTMLSelectElement
    expect(access.value).toBe('public')
    access.value = 'private'
    access.dispatchEvent(new Event('change'))
    await settle()
    const req = await respond('PATCH', URL, makeType({ isPublic: false }))
    expect(req.body).toEqual({ isPublic: false })
    await respond('GET', URL, makeType({ id: 't1', isPublic: false, formJson: json }))
    expect(access.value).toBe('private')
    expect(text()).toContain('Only signed-in users of your organisation')
    expect(byTestId<HTMLInputElement>('element-title-input-0').value).toBe('Unsaved')
  })

  it('shows the old access again when the change fails', async () => {
    const { settle, el, respond, text } = await setup()
    const access = el.querySelector('#access') as HTMLSelectElement
    access.value = 'private'
    access.dispatchEvent(new Event('change'))
    await settle()
    await respond('PATCH', URL, 500)
    expect(access.value).toBe('public')
    expect(text()).toContain('Failed to change the access.')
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
    await respond('GET', URL, makeType({ id: 't1', title: 'Renamed', formJson: json }))
    expect(el.querySelector('h1')!.textContent).toBe('Renamed')
    expect(text()).not.toContain('Cancel')
  })

  it('keeps the new name in its field when a rename fails', async () => {
    const { button, settle, el, input, respond } = await setup()
    button('Rename')[0].click()
    await settle()
    await input(el.querySelector('form input') as HTMLInputElement, 'Renamed')
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
    await settle()
    await respond('PATCH', URL, 500)
    expect((el.querySelector('form input') as HTMLInputElement).value).toBe('Renamed')
  })
})
