import { relativeTime, shortDuration } from './format'

describe('relativeTime', () => {
  const now = Date.parse('2026-06-01T12:00:00Z')
  const ago = (ms: number) => relativeTime(new Date(now - ms).toISOString(), now)

  it('says just now under a minute', () => {
    expect(ago(30_000)).toBe('just now')
  })

  it('uses the largest whole unit', () => {
    const fmt = new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' })
    expect(ago(5 * 60_000)).toBe(fmt.format(-5, 'minute'))
    expect(ago(3 * 3_600_000)).toBe(fmt.format(-3, 'hour'))
    expect(ago(2 * 86_400_000)).toBe(fmt.format(-2, 'day'))
  })
})

describe('shortDuration', () => {
  it('picks one unit and never goes negative', () => {
    expect([-5, 45_000, 12 * 60_000, 3 * 3_600_000, 2 * 86_400_000].map(shortDuration)).toEqual([
      '0s',
      '45s',
      '12m',
      '3h',
      '2d',
    ])
  })
})
