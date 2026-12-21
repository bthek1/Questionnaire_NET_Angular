import { batteryStatus, formStatus } from './form-status'
import { makeBattery, makeSlot } from '@/testing/fixtures'

describe('formStatus', () => {
  it('is pending without history, in progress with it, submitted once submitted', () => {
    expect(formStatus({ startedAt: null, submittedAt: null })).toBe('pending')
    expect(formStatus({ startedAt: '2026-01-01T00:00:00Z', submittedAt: null })).toBe('in_progress')
    expect(
      formStatus({ startedAt: '2026-01-01T00:00:00Z', submittedAt: '2026-01-02T00:00:00Z' }),
    ).toBe('submitted')
    // Forms submitted before the event log existed have no startedAt.
    expect(formStatus({ startedAt: null, submittedAt: '2026-01-02T00:00:00Z' })).toBe('submitted')
  })
})

describe('batteryStatus', () => {
  it('follows the slots', () => {
    expect(batteryStatus(makeBattery({ forms: [makeSlot(), makeSlot()] }))).toBe('pending')
    expect(
      batteryStatus(
        makeBattery({ forms: [makeSlot({ submittedAt: '2026-01-02T00:00:00Z' }), makeSlot()] }),
      ),
    ).toBe('in_progress')
    expect(
      batteryStatus(makeBattery({ forms: [makeSlot({ startedAt: '2026-01-02T00:00:00Z' })] })),
    ).toBe('in_progress')
    expect(batteryStatus(makeBattery({ isComplete: true }))).toBe('submitted')
  })
})
