import type {
  Battery,
  BatterySlot,
  BatteryType,
  CommandLogEntry,
  Form,
  FormType,
  Paged,
} from '@/types'

export function makeType(overrides: Partial<FormType> = {}): FormType {
  return {
    id: 't1',
    title: 'Mood Check',
    formJson: {
      title: 'Mood Check',
      pages: [{ name: 'p1', elements: [{ type: 'rating', name: 'mood' }] }],
      calculatedValues: [{ name: 'mood_score', expression: '{mood} * 2' }],
    },
    isPublic: true,
    createdAt: '2026-01-02T00:00:00Z',
    updatedAt: '2026-01-02T00:00:00Z',
    ...overrides,
  }
}

export function makeInstance(overrides: Partial<Form> = {}): Form {
  return {
    id: 'q1',
    formTypeId: 't1',
    formType: makeType(),
    name: 'Run',
    shareToken: 'token-abc',
    answers: {},
    metrics: {},
    startedAt: null,
    submittedAt: null,
    surveyJsonSnapshot: {},
    createdAt: '2026-01-02T00:00:00Z',
    updatedAt: '2026-01-02T00:00:00Z',
    tenantId: 'org',
    ...overrides,
  }
}

export function makeBatteryType(overrides: Partial<BatteryType> = {}): BatteryType {
  return {
    id: 'bt1',
    title: 'Intake',
    description: null,
    formTypeIds: ['t1'],
    createdAt: '2026-01-02T00:00:00Z',
    updatedAt: '2026-01-02T00:00:00Z',
    ...overrides,
  }
}

export function makeSlot(overrides: Partial<BatterySlot> = {}): BatterySlot {
  return {
    order: 0,
    formId: 'q1',
    shareToken: 'token-abc',
    formTypeName: 'Mood Check',
    startedAt: null,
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
    forms: [makeSlot()],
    isComplete: false,
    isPublic: true,
    createdAt: '2026-01-02T00:00:00Z',
    updatedAt: '2026-01-02T00:00:00Z',
    tenantId: 'org',
    ...overrides,
  }
}

/** One page of a list endpoint. */
export function paged<T>(items: T[], overrides: Partial<Paged<T>> = {}): Paged<T> {
  return { items, total: items.length, page: 1, pageSize: 25, ...overrides }
}

/** A change history row: an update of form type t1 by user u1, with no fields. */
export function makeEntry(overrides: Partial<CommandLogEntry> = {}): CommandLogEntry {
  return {
    id: 'c1',
    at: '2026-12-20T08:00:00Z',
    userId: 'u1',
    visitor: null,
    command: 'UpdateFormType',
    entity: 'form_type',
    entityId: 't1',
    action: 'updated',
    label: 'Intake',
    changes: {},
    exists: true,
    ...overrides,
  }
}
