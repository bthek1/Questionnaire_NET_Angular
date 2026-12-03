import type { Battery, BatterySlot, BatteryType, Questionnaire, QuestionnaireType } from '@/types'

export function makeType(overrides: Partial<QuestionnaireType> = {}): QuestionnaireType {
  return {
    id: 't1',
    title: 'Mood Check',
    questionnaireJson: {
      title: 'Mood Check',
      pages: [{ name: 'p1', elements: [{ type: 'rating', name: 'mood' }] }],
      calculatedValues: [{ name: 'mood_score', expression: '{mood} * 2' }],
    },
    createdAt: '2026-01-02T00:00:00Z',
    updatedAt: '2026-01-02T00:00:00Z',
    ...overrides,
  }
}

export function makeInstance(overrides: Partial<Questionnaire> = {}): Questionnaire {
  return {
    id: 'q1',
    questionnaireTypeId: 't1',
    questionnaireType: makeType(),
    name: 'Run',
    shareToken: 'token-abc',
    answers: {},
    submittedAt: null,
    createdAt: '2026-01-02T00:00:00Z',
    updatedAt: '2026-01-02T00:00:00Z',
    ...overrides,
  }
}

export function makeBatteryType(overrides: Partial<BatteryType> = {}): BatteryType {
  return {
    id: 'bt1',
    title: 'Intake',
    questionnaireTypeIds: ['t1'],
    createdAt: '2026-01-02T00:00:00Z',
    updatedAt: '2026-01-02T00:00:00Z',
    ...overrides,
  }
}

export function makeSlot(overrides: Partial<BatterySlot> = {}): BatterySlot {
  return {
    order: 0,
    questionnaireId: 'q1',
    shareToken: 'token-abc',
    questionnaireTypeName: 'Mood Check',
    submittedAt: null,
    ...overrides,
  }
}

export function makeBattery(overrides: Partial<Battery> = {}): Battery {
  return {
    id: 'b1',
    batteryTypeId: 'bt1',
    batteryTypeName: 'Intake',
    name: 'Intake run',
    shareToken: 'battery-token',
    questionnaires: [makeSlot()],
    isComplete: false,
    createdAt: '2026-01-02T00:00:00Z',
    updatedAt: '2026-01-02T00:00:00Z',
    ...overrides,
  }
}
