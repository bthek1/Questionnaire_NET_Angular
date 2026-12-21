import { ElementFactory, Model } from 'survey-core'
import { evaluateMetrics } from '@/lib/metrics'
import { TEMPLATES } from './templates'

const showcase = TEMPLATES.find((t) => t.id === 'showcase')!.formJson

function metrics(answers: Record<string, unknown>) {
  return Object.fromEntries(evaluateMetrics(showcase, answers).map((m) => [m.name, m.value]))
}

describe('TEMPLATES', () => {
  it.each(TEMPLATES.map((t) => [t.id, t.formJson]))('%s is valid SurveyJS JSON', (_, json) => {
    // `title` on a calculated value is ours: the label of the metric card.
    const errors = (new Model(json).jsonErrors ?? [])
      .map((e) => e.message)
      .filter((m) => m !== "Unknown property in class 'calculatedvalue': 'title'.")
    expect(errors).toEqual([])
  })

  it('shows every question type of the installed SurveyJS', () => {
    const used = new Set(
      [...JSON.stringify(showcase).matchAll(/"type":"(\w+)"/g)].map((match) => match[1]),
    )
    const missing = ElementFactory.Instance.getAllTypes().filter((type) => !used.has(type))
    expect(missing).toEqual([])
  })

  it('loads nothing from another site', () => {
    expect(JSON.stringify(showcase)).not.toMatch(/"imageLink":"http/)
  })
})

describe('showcase metrics', () => {
  it('gives every metric a readable value without answers', () => {
    expect(metrics({})).toMatchObject({
      display_name: 'Guest',
      bmi_band: 'Not answered',
      wellbeing_band: 'Not answered',
      quiz_result: 'Skipped',
      risk_points: 0,
      risk_level: 'Low',
    })
  })

  it('scores answers', () => {
    expect(
      metrics({
        multipletext_name: { first_name: 'Ada' },
        height_cm: 180,
        weight_kg: 100,
        matrix_wellbeing: { physical: 4, mental: 3, social: 5, financial: 3 },
        rating_for_expression: 7,
        rating_stars: 4,
        rating_smileys: 5,
        stay_start: '2026-01-10',
        stay_end: '2026-01-15',
        matrix_budget: [
          { item: 'Physiotherapy', sessions: 4, price: 90, cost: 360 },
          { item: 'Gym', sessions: 2, price: 25, cost: 50 },
        ],
        show_bonus: true,
        quiz_heart: 4,
        quiz_vitamin: 'Vitamin D',
        quiz_organs: ['Kidney', 'Liver'],
        smoke_status: 'yes',
        has_chronic_condition: true,
        chronic_conditions: ['Hypertension', 'Chronic pain'],
        slider_pain: 8,
      }),
    ).toMatchObject({
      display_name: 'Ada',
      bmi: 30.9,
      bmi_band: 'Above usual range',
      wellbeing_percent: 75,
      wellbeing_band: 'Thriving',
      health_score: 70,
      average_rating: 4.5,
      stay_days: 5,
      budget_total: 410,
      quiz_score: 3,
      quiz_result: 'Pass',
      risk_points: 6,
      risk_level: 'High',
    })
  })
})

describe('showcase logic', () => {
  it('runs the triggers, the resets and the page condition', () => {
    const model = new Model(showcase)
    model.setValue('urgency', 5)
    expect(model.getValue('priority')).toBe('High')

    model.setValue('home_address', '1 Road')
    model.setValue('same_address', true)
    expect(model.getValue('postal_address')).toBe('1 Road')

    model.setValue('plan', 'Standard')
    expect(model.getValue('plan_sessions')).toBe(4)

    model.setValue('dropdown_basic', 'au')
    model.setValue('dropdown_region', 'nsw')
    model.setValue('dropdown_basic', 'nz')
    expect(model.getValue('dropdown_region')).toBeUndefined()

    const quiz = model.getPageByName('page_quiz')
    expect(quiz.isVisible).toBe(true)
    model.setValue('show_bonus', false)
    expect(quiz.isVisible).toBe(false)

    model.currentPage = model.getPageByName('page_advanced_logic')
    model.setValue('next_step', 'skip')
    expect(model.currentPage.name).toBe('page_summary')
  })

  it('keeps changed answers when a stored form is loaded again', () => {
    const stored = {
      dropdown_basic: 'nz',
      dropdown_region: 'otago',
      plan: 'Standard',
      plan_sessions: 5,
    }
    const model = new Model(showcase)
    model.data = structuredClone(stored)
    expect(model.data).toMatchObject(stored)
  })
})
