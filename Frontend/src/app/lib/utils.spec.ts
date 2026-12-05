import { cn } from '@/lib/utils'

describe('cn()', () => {
  it('merges class names', () => {
    expect(cn('foo', 'bar')).toBe('foo bar')
  })

  it('handles conditional classes', () => {
    const cond = false
    expect(cn('foo', cond && 'bar', 'baz')).toBe('foo baz')
  })

  it('deduplicates tailwind utilities (last wins)', () => {
    expect(cn('text-red-500', 'text-blue-500')).toBe('text-blue-500')
  })

  it('handles undefined and null gracefully', () => {
    expect(cn('foo', undefined, null as unknown as string, 'bar')).toBe('foo bar')
  })

  it('returns empty string when no classes given', () => {
    expect(cn()).toBe('')
  })
})
