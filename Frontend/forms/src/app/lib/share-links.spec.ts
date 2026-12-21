import { TestBed } from '@angular/core/testing'
import { AuthService } from '@shared/api/auth.service'
import { setupHttp } from '@/api/testing'
import { ShareLinks } from '@/lib/share-links'

describe('ShareLinks', () => {
  it('builds the URLs of the own organisation on the current origin', () => {
    const http = setupHttp()
    TestBed.inject(AuthService).load().subscribe()
    http
      .expectOne('/api/auth/token')
      .flush({ user: { id: 'u1', email: 'a@example.com', tenantId: 'org' } })
    const links = TestBed.inject(ShareLinks)
    const base = `${document.location.origin}/o/org`
    expect(links.form('abc-123')).toBe(`${base}/take/abc-123`)
    expect(links.battery('xyz')).toBe(`${base}/take-battery/xyz`)
    expect(links.publicPage()).toBe(`${base}/forms`)
  })
})
