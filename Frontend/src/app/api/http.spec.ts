import { HttpClient } from '@angular/common/http'
import { TestBed } from '@angular/core/testing'
import { firstValueFrom } from 'rxjs'
import { unwrapList } from './http'
import { setupHttp } from './testing'

describe('apiInterceptor', () => {
  afterEach(() => localStorage.clear())

  it('adds the Bearer token from localStorage', () => {
    localStorage.setItem('access_token', 'tok123')
    const http = setupHttp()
    TestBed.inject(HttpClient).get('/api/x/').subscribe()
    expect(http.expectOne('/api/x/').request.headers.get('Authorization')).toBe('Bearer tok123')
  })

  it('sends no Authorization header without a token', () => {
    const http = setupHttp()
    TestBed.inject(HttpClient).get('/api/x/').subscribe()
    expect(http.expectOne('/api/x/').request.headers.has('Authorization')).toBe(false)
  })

  it('maps a problem detail to an Error with that message', async () => {
    const http = setupHttp()
    const result = firstValueFrom(TestBed.inject(HttpClient).get('/api/x/'))
    http
      .expectOne('/api/x/')
      .flush({ status: 404, detail: 'Form not found.' }, { status: 404, statusText: 'Not Found' })
    await expect(result).rejects.toThrow('Form not found.')
  })

  it('maps a validation problem to its first field message', async () => {
    const http = setupHttp()
    const result = firstValueFrom(TestBed.inject(HttpClient).get('/api/x/'))
    http
      .expectOne('/api/x/')
      .flush(
        { status: 400, errors: { title: ['The Title field is required.'] } },
        { status: 400, statusText: 'Bad Request' },
      )
    await expect(result).rejects.toThrow('The Title field is required.')
  })

  it('falls back to the HTTP message when the body has none', async () => {
    const http = setupHttp()
    const result = firstValueFrom(TestBed.inject(HttpClient).get('/api/x/'))
    http.expectOne('/api/x/').flush(null, { status: 500, statusText: 'Server Error' })
    await expect(result).rejects.toThrow(/500/)
  })
})

describe('unwrapList', () => {
  it('returns plain arrays unchanged', () => {
    expect(unwrapList([1, 2])).toEqual([1, 2])
  })

  it('unwraps paginated results', () => {
    expect(unwrapList({ results: [3] })).toEqual([3])
  })
})
