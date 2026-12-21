import { DOCUMENT } from '@angular/core'
import { TestBed } from '@angular/core/testing'
import { FullPageNavigation, safeReturnUrl } from './sign-in'

describe('safeReturnUrl', () => {
  it.each([
    ['/forms/1/results?tab=2', '/forms/1/results?tab=2'],
    [undefined, '/form-types'],
    ['', '/form-types'],
    ['https://evil.example', '/form-types'],
    ['//evil.example/path', '/form-types'],
    ['/auth/login?returnUrl=%2Fforms', '/form-types'],
    ['/auth', '/form-types'],
    ['/authors', '/authors'],
  ])('maps %s to %s', (url, expected) => {
    expect(safeReturnUrl(url)).toBe(expected)
  })
})

describe('FullPageNavigation', () => {
  it('loads the URL as a new page', () => {
    const assign = vi.fn()
    TestBed.configureTestingModule({
      providers: [{ provide: DOCUMENT, useValue: { location: { assign } } }],
    })
    TestBed.inject(FullPageNavigation).assign('/auth/login')
    expect(assign).toHaveBeenCalledWith('/auth/login')
  })
})
