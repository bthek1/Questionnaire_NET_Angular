import { TestBed } from '@angular/core/testing'
import type { Model } from 'survey-core'
import { SurveyRenderer } from './survey-renderer'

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
  const model = () => (fixture.componentInstance as unknown as { model: () => Model }).model()
  return { fixture, el: fixture.nativeElement as HTMLElement, completed, model }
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
})
