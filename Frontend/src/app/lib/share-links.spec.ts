import { TestBed } from '@angular/core/testing'
import { ShareLinks } from '@/lib/share-links'

describe('ShareLinks', () => {
  const links = () => TestBed.inject(ShareLinks)

  it('builds the form take URL on the current origin', () => {
    expect(links().form('abc-123')).toBe(`${document.location.origin}/take/abc-123`)
  })

  it('builds the battery take URL on the current origin', () => {
    expect(links().battery('xyz')).toBe(`${document.location.origin}/take-battery/xyz`)
  })
})
