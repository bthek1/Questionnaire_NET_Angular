import { TestBed } from '@angular/core/testing'
import type { Model, QuestionFileModel, QuestionPanelDynamicModel } from 'survey-core'
import { ANSWER_TOO_LARGE } from '@/lib/answer-limits'
import { SurveyRenderer, type ValueChange } from './survey-renderer'
import type { Step } from '@/lib/respondent-commands'

// jsdom has no ResizeObserver, and survey-angular-ui's scroll container needs one.
beforeAll(() => {
  globalThis.ResizeObserver ??= class {
    observe = vi.fn()
    unobserve = vi.fn()
    disconnect = vi.fn()
  }
})

// Page specs stub SurveyRenderer. This spec renders the real, patched survey-angular-ui,
// so a broken patch or a survey-core upgrade fails here first.
function setup(surveyJson: object, inputs: Record<string, unknown> = {}) {
  const fixture = TestBed.createComponent(SurveyRenderer)
  fixture.componentRef.setInput('surveyJson', surveyJson)
  for (const [key, value] of Object.entries(inputs)) fixture.componentRef.setInput(key, value)
  fixture.detectChanges()
  const completed: object[] = []
  fixture.componentInstance.complete.subscribe((data) => completed.push(data))
  const changes: ValueChange[] = []
  fixture.componentInstance.valueChanged.subscribe((c) => changes.push(c))
  const pages: number[] = []
  fixture.componentInstance.pageChanged.subscribe((p) => pages.push(p))
  const model = () => (fixture.componentInstance as unknown as { model: () => Model }).model()
  return { fixture, el: fixture.nativeElement as HTMLElement, completed, changes, pages, model }
}

const json = {
  title: 'Mood Check',
  elements: [
    { type: 'text', name: 'name', title: 'Your name' },
    { type: 'expression', name: 'last', expression: '{prior_score}' },
  ],
}

describe('SurveyRenderer', () => {
  it('renders the survey title and questions', () => {
    const { el } = setup(json)
    expect(el.textContent).toContain('Mood Check')
    expect(el.textContent).toContain('Your name')
  })

  it('emits the answers on complete', () => {
    const { model, completed } = setup(json)
    model().setValue('name', 'Ada')
    model().doComplete()

    expect(completed).toEqual([expect.objectContaining({ name: 'Ada' })])
  })

  it('exposes prior answers as prior_<key> variables', () => {
    const { model } = setup(json, { priorAnswers: { score: 12 } })
    expect(model().getVariable('prior_score')).toBe(12)
  })

  it('builds a new model when the JSON changes', () => {
    const { fixture, model, el } = setup(json)
    const first = model()

    fixture.componentRef.setInput('surveyJson', { ...json, title: 'Second' })
    fixture.detectChanges()

    expect(model()).not.toBe(first)
    expect(el.textContent).toContain('Second')
  })

  it('lets a themeJson in the survey win over the theme input', () => {
    const themeJson = { cssVariables: { '--sjs-primary-backcolor': 'rgb(1, 2, 3)' } }
    const { model } = setup({ ...json, themeJson }, { theme: 'Flat' })
    expect(model().themeVariables['--sjs-primary-backcolor']).toBe('rgb(1, 2, 3)')
  })

  it('shows answers read-only without page navigation', () => {
    const { model } = setup(json, { readOnly: true })
    expect(model().mode).toBe('display')
    expect(model().showNavigationButtons).toBe(false)
  })

  describe('files', () => {
    const file = (chars: number) => ({
      name: 'a.jpg',
      type: 'image/jpeg',
      content: 'x'.repeat(chars),
    })
    const MB = 1024 * 1024
    const question = { type: 'file', name: 'photo', allowMultiple: true }
    const errors = (q: { errors: { getText(): string }[] }) => q.errors.map((e) => e.getText())
    const settled = () => new Promise((resolve) => setTimeout(resolve))

    it('refuses a file over 5 MB, unless the form asks for less', () => {
      const { model } = setup({
        elements: [question, { type: 'file', name: 'small', maxSize: 2048 }],
      })
      for (const [name, size, text] of [
        ['photo', 5 * MB + 1, '5.00 MB'],
        ['small', 2049, '2 KB'],
      ] as const) {
        const q = model().getQuestionByName(name) as QuestionFileModel
        q.loadFiles([new File([new Uint8Array(size)], 'a.jpg')])
        expect(errors(q)).toEqual([`The file size should not exceed ${text}.`])
        expect(q.isEmpty()).toBe(true)
      }
    })

    it('keeps the files it has when one more is too much for the answer', async () => {
      const { model, changes } = setup({ elements: [question] })
      const q = model().getQuestionByName('photo') as QuestionFileModel
      q.value = [file(4 * MB)]
      q.value = [file(4 * MB), file(4 * MB)]
      await settled()
      expect(q.value).toHaveLength(1)
      expect((model().data as { photo: unknown[] }).photo).toHaveLength(1)
      expect(changes).toHaveLength(1)
      expect(errors(q)).toEqual([ANSWER_TOO_LARGE])
      q.value = [file(10)]
      await settled()
      expect(changes).toHaveLength(2)
    })

    it('does the same inside a dynamic panel', async () => {
      const { model, changes } = setup({
        elements: [
          { type: 'paneldynamic', name: 'items', panelCount: 1, templateElements: [question] },
        ],
      })
      const panel = model().getQuestionByName('items') as QuestionPanelDynamicModel
      const q = panel.panels[0].getQuestionByName('photo') as QuestionFileModel
      expect(q.maxSize).toBe(5 * MB)
      const before = changes.length
      q.value = [file(4 * MB), file(4 * MB)]
      await settled()
      expect(changes).toHaveLength(before)
      expect(JSON.stringify(model().data).length).toBeLessThan(MB)
      expect(q.isEmpty()).toBe(true)
      expect(errors(panel)).toEqual([ANSWER_TOO_LARGE])
    })
  })

  it('scrolls a named question into view and ignores an unknown one', () => {
    const { fixture, model } = setup(json)
    const target = document.createElement('div')
    target.id = model().getQuestionByName('name').id
    const scroll = vi.fn()
    target.scrollIntoView = scroll
    const find = vi.spyOn(document, 'getElementById')
    find.mockImplementation((id) => (id === target.id ? target : null))
    fixture.componentInstance.reveal('name')
    fixture.componentInstance.reveal('gone')
    find.mockRestore()
    expect(scroll).toHaveBeenCalledExactlyOnceWith({ block: 'nearest' })
  })

  describe('change events', () => {
    const paged = {
      pages: [
        {
          name: 'p1',
          elements: [
            { type: 'text', name: 'name', title: 'Your name', defaultValue: 'Anon' },
            { type: 'text', name: 'age', inputType: 'number' },
            { type: 'expression', name: 'double', expression: '{age} * 2' },
          ],
        },
        { name: 'p2', elements: [{ type: 'boolean', name: 'ok' }] },
      ],
    }

    function readySteps(surveyJson: object) {
      const fixture = TestBed.createComponent(SurveyRenderer)
      const ready: Step[] = []
      fixture.componentInstance.ready.subscribe((s) => ready.push(s))
      fixture.componentRef.setInput('surveyJson', surveyJson)
      fixture.detectChanges()
      TestBed.tick()
      return { fixture, ready }
    }

    it('emits ready with defaults applied, once per model', () => {
      const { fixture, ready } = readySteps(paged)
      // An expression with no input is stored as 0.
      expect(ready).toEqual([{ data: { name: 'Anon', double: 0 }, pageNo: 0 }])

      fixture.componentRef.setInput('surveyJson', { ...paged, title: 'Again' })
      fixture.detectChanges()
      TestBed.tick()
      expect(ready).toHaveLength(2)
    })

    it('emits a value change with the question title', () => {
      const { model, changes } = setup(paged)
      model().setValue('name', 'Ada')
      expect(changes).toContainEqual({
        name: 'name',
        value: 'Ada',
        title: 'Your name',
        derived: false,
      })
    })

    it('marks expression results as derived', () => {
      const { model, changes } = setup(paged)
      model().setValue('age', 4)
      expect(changes).toContainEqual({ name: 'double', value: 8, title: 'double', derived: true })
    })

    it('emits the new page number', () => {
      const { model, pages } = setup(paged)
      model().nextPage()
      model().prevPage()
      expect(pages).toEqual([1, 0])
    })

    it('restores answers and page without emitting events', () => {
      const { fixture, model, changes, pages } = setup(paged)
      fixture.componentInstance.restore({ data: { name: 'Bo', age: 3, ok: true }, pageNo: 1 })

      expect(model().data).toEqual({ name: 'Bo', age: 3, ok: true, double: 6 })
      expect(model().currentPageNo).toBe(1)
      expect(changes).toEqual([])
      expect(pages).toEqual([])
    })

    it('a restore replaces answers, it does not merge them', () => {
      const { fixture, model } = setup(paged)
      model().setValue('age', 9)
      const actual = fixture.componentInstance.restore({ data: { name: 'Bo' }, pageNo: 0 })
      expect(model().data).toEqual({ name: 'Bo', double: 0 })
      expect(actual).toEqual({ data: { name: 'Bo', double: 0 }, pageNo: 0 })
    })

    it('emits changes after a restore again', () => {
      const { fixture, model, changes } = setup(paged)
      fixture.componentInstance.restore({ data: {}, pageNo: 0 })
      model().setValue('name', 'Cy')
      expect(changes.map((c) => c.name)).toEqual(['name'])
    })

    // Findings about SurveyJS that decide which events the log must record.
    it('reports a hidden answer cleared on complete as a value change', () => {
      const { model, changes } = setup({
        elements: [
          { type: 'boolean', name: 'smoker' },
          { type: 'text', name: 'packs', visibleIf: '{smoker} = true' },
        ],
      })
      model().setValue('smoker', true)
      model().setValue('packs', '3')
      model().setValue('smoker', false)
      changes.length = 0
      model().doComplete()
      expect(model().data).toEqual({ smoker: false })
      expect(changes.map((c) => [c.name, c.value])).toEqual([['packs', undefined]])
    })

    // The trigger's change arrives before the change that fired it. Expressions behave
    // the same way, so a log can hold a derived value before its source.
    it('reports a value set by a trigger as a value change, before its cause', () => {
      const { model, changes } = setup({
        elements: [
          { type: 'text', name: 'a' },
          { type: 'text', name: 'b' },
        ],
        triggers: [{ type: 'setvalue', expression: "{a} = 'x'", setToName: 'b', setValue: 'y' }],
      })
      model().setValue('a', 'x')
      expect(changes.map((c) => [c.name, c.value])).toEqual([
        ['b', 'y'],
        ['a', 'x'],
      ])
    })
  })
})
