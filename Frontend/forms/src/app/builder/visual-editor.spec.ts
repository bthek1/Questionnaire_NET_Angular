import { TestBed } from '@angular/core/testing'
import type { Json } from '@/lib/element-props'
import { VisualEditor } from './visual-editor'

const paged: Json = {
  title: 'Mood',
  pages: [
    {
      name: 'p1',
      elements: [
        { type: 'radiogroup', name: 'q1', title: 'Feeling', choices: ['Good', 'Bad'], x_keep: 1 },
        { type: 'rating', name: 'q2' },
        { type: 'text', name: 'q3', inputType: 'email' },
      ],
    },
    { name: 'p2', elements: [] },
  ],
}

/** Records every value VisualEditor writes to its surveyJson model. */
function setup(json: Json = paged) {
  const fixture = TestBed.createComponent(VisualEditor)
  const emitted: Json[] = []
  fixture.componentRef.setInput('surveyJson', json)
  fixture.componentInstance.surveyJson.subscribe((next) => emitted.push(next))
  fixture.detectChanges()
  const el = fixture.nativeElement as HTMLElement
  const byTestId = <E extends HTMLElement>(id: string) =>
    el.querySelector(`[data-testid="${id}"]`) as E
  const all = <E extends HTMLElement>(selector: string) => [...el.querySelectorAll<E>(selector)]
  const tick = () => fixture.detectChanges()
  const click = (target: HTMLElement) => {
    target.click()
    tick()
  }
  const type = (
    target: HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement,
    value: string,
    event = 'input',
  ) => {
    target.value = value
    target.dispatchEvent(new Event(event))
    tick()
  }
  // What Save sends: JSON.stringify drops the keys a cleared field sets to undefined.
  const last = () => JSON.parse(JSON.stringify(emitted[emitted.length - 1])) as Json
  const elements = (pi = 0) => (last()['pages'] as Json[])[pi]['elements'] as Json[]
  const expand = (ei: number) => click(byTestId(`element-expand-btn-${ei}`))
  return { el, emitted, byTestId, all, click, type, last, elements, expand }
}

describe('VisualEditor structure', () => {
  it('adds a numbered text question to the right page', () => {
    const t = setup()
    t.click(t.byTestId('add-question-btn-1'))

    expect(t.elements(1)).toEqual([{ type: 'text', name: 'question1', title: '' }])
    expect(t.elements(0)).toHaveLength(3)
  })

  it('moves a question down and up, and disables moves past either end', () => {
    const t = setup()
    const up = () => t.all<HTMLButtonElement>('[aria-label="Move question up"]')
    const down = () => t.all<HTMLButtonElement>('[aria-label="Move question down"]')
    expect(up()[0].disabled).toBe(true)
    expect(down()[2].disabled).toBe(true)

    t.click(down()[0])
    expect(t.elements().map((e) => e['name'])).toEqual(['q2', 'q1', 'q3'])
    t.click(up()[2])
    expect(t.elements().map((e) => e['name'])).toEqual(['q2', 'q3', 'q1'])
    // The moved question keeps its unknown property.
    expect(t.elements()[2]['x_keep']).toBe(1)
  })

  it('deletes a question', () => {
    const t = setup()
    t.click(t.all('[aria-label="Delete question"]')[1])

    expect(t.elements().map((e) => e['name'])).toEqual(['q1', 'q3'])
  })

  it('adds, reorders, titles and deletes pages, but never the last one', () => {
    const t = setup()
    t.click(t.byTestId('add-page-btn'))
    expect((t.last()['pages'] as Json[]).map((p) => p['name'])).toEqual(['p1', 'p2', 'page3'])

    t.click(t.all('[aria-label="Move page down"]')[0])
    expect((t.last()['pages'] as Json[]).map((p) => p['name'])).toEqual(['p2', 'p1', 'page3'])

    t.type(t.el.querySelector('[aria-label="Page 1 title"]')!, 'Intro')
    expect((t.last()['pages'] as Json[])[0]['title']).toBe('Intro')
    t.type(t.el.querySelector('[aria-label="Page 1 title"]')!, '')
    expect((t.last()['pages'] as Json[])[0]).not.toHaveProperty('title')

    t.click(t.all('[aria-label="Delete page"]')[0])
    t.click(t.all('[aria-label="Delete page"]')[0])
    expect(t.last()['pages']).toHaveLength(1)
    expect(t.all<HTMLButtonElement>('[aria-label="Delete page"]')[0].disabled).toBe(true)
  })

  it('edits a survey without pages through its top-level elements', () => {
    const t = setup({ title: 'Flat', elements: [{ type: 'text', name: 'a' }] })
    expect(t.byTestId('add-page-btn')).toBeNull()

    t.click(t.byTestId('add-question-btn-0'))
    expect(t.last()['elements']).toEqual([
      { type: 'text', name: 'a' },
      { type: 'text', name: 'question2', title: '' },
    ])
    expect(t.last()).not.toHaveProperty('pages')
  })

  it('shows the unknown-properties badge only for unknown top-level keys', () => {
    expect(setup().byTestId('unknown-props-badge')).toBeNull()
    TestBed.resetTestingModule()
    expect(setup({ ...paged, triggers: [] }).byTestId('unknown-props-badge')).not.toBeNull()
  })
})

describe('ElementEditor fields', () => {
  it('sets the title, and removes it again when cleared', () => {
    const t = setup()
    t.expand(0)
    t.type(t.byTestId('element-title-input-0'), 'How are you?')
    expect(t.elements()[0]['title']).toBe('How are you?')

    t.type(t.byTestId('element-title-input-0'), '')
    expect(t.elements()[0]).not.toHaveProperty('title')
  })

  it('stores isRequired only when checked', () => {
    const t = setup()
    t.expand(0)
    const box = t.byTestId<HTMLInputElement>('element-required-checkbox-0')

    box.checked = true
    box.dispatchEvent(new Event('change'))
    expect(t.elements()[0]['isRequired']).toBe(true)

    box.checked = false
    box.dispatchEvent(new Event('change'))
    expect(t.elements()[0]).not.toHaveProperty('isRequired')
  })

  it('parses choices one per line, with value | label', () => {
    const t = setup()
    t.expand(0)
    t.type(t.byTestId('choices-textarea'), 'Good\n\nok | Okay\n')

    expect(t.elements()[0]['choices']).toEqual(['Good', { value: 'ok', text: 'Okay' }])
    expect(t.elements()[0]['x_keep']).toBe(1)
  })

  it('maps the layout select to colCount, and drops it for Vertical', () => {
    const t = setup()
    t.expand(0)
    const select = () => t.byTestId('element-editor-0').querySelector('select')!

    t.type(select(), '-1', 'change')
    expect(t.elements()[0]['colCount']).toBe(-1)
    t.type(select(), '3', 'change')
    expect(t.elements()[0]['colCount']).toBe(3)
    t.type(select(), '0', 'change')
    expect(t.elements()[0]).not.toHaveProperty('colCount')
  })

  it('edits the rating range as numbers', () => {
    const t = setup()
    t.expand(1)
    const [min, max] = [
      ...t.byTestId('element-editor-1').querySelectorAll('input[type="number"]'),
    ] as HTMLInputElement[]
    expect([min.value, max.value]).toEqual(['1', '5'])

    t.type(max, '10')
    expect(t.elements()[1]['rateMax']).toBe(10)
  })

  it('drops inputType when set back to text', () => {
    const t = setup()
    t.expand(2)
    const select = () => t.byTestId('element-editor-2').querySelector('select')!
    expect(select().value).toBe('email')

    t.type(select(), 'number', 'change')
    expect(t.elements()[2]['inputType']).toBe('number')
    t.type(select(), 'text', 'change')
    expect(t.elements()[2]).not.toHaveProperty('inputType')
  })

  it('lists unknown question properties without editing them', () => {
    const t = setup()
    t.expand(0)
    const box = t.byTestId('other-properties')
    expect(box.textContent).toContain('Other properties (1)')

    t.click(box.querySelector('button')!)
    expect(box.textContent).toContain('x_keep:')
    expect(t.emitted).toHaveLength(0)
  })
})

describe('Survey settings', () => {
  const settings = () => {
    const t = setup()
    const selects = t.byTestId('survey-settings').querySelectorAll('select')
    return { ...t, progress: selects[0], numbers: selects[1] }
  }

  it('sets the title and drops it when cleared', () => {
    const t = settings()
    const title = t.byTestId<HTMLInputElement>('survey-title-input')
    t.type(title, 'New mood')
    expect(t.last()['title']).toBe('New mood')
    t.type(title, '')
    expect(t.last()).not.toHaveProperty('title')
    expect(t.last()['pages']).toEqual(paged['pages'])
  })

  it('stores question numbers as SurveyJS reads them: false, a mode, or no key', () => {
    const t = settings()
    t.type(t.numbers, 'off', 'change')
    expect(t.last()['showQuestionNumbers']).toBe(false)
    expect(t.numbers.value).toBe('off')
    t.type(t.numbers, 'onPage', 'change')
    expect(t.last()['showQuestionNumbers']).toBe('onPage')
    t.type(t.numbers, '', 'change')
    expect(t.last()).not.toHaveProperty('showQuestionNumbers')
  })

  it('sets the progress bar and drops it when off', () => {
    const t = settings()
    t.type(t.progress, 'top', 'change')
    expect(t.last()['showProgressBar']).toBe('top')
    t.type(t.progress, '', 'change')
    expect(t.last()).not.toHaveProperty('showProgressBar')
  })
})
