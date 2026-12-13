import { HttpClient } from '@angular/common/http'
import { TestBed } from '@angular/core/testing'
import { Router } from '@angular/router'
import { firstValueFrom } from 'rxjs'
import { AuthService } from './auth.service'
import { isNotFound } from './http'
import { setupHttp } from './testing'

describe('apiInterceptor', () => {
  it('maps a problem detail to an Error with that message', async () => {
    const http = setupHttp()
    const result = firstValueFrom(TestBed.inject(HttpClient).get('/api/x'))
    http
      .expectOne('/api/x')
      .flush({ status: 404, detail: 'Form not found.' }, { status: 404, statusText: 'Not Found' })
    await expect(result).rejects.toThrow('Form not found.')
  })

  it('maps a validation problem to its first field message', async () => {
    const http = setupHttp()
    const result = firstValueFrom(TestBed.inject(HttpClient).get('/api/x'))
    http
      .expectOne('/api/x')
      .flush(
        { status: 400, errors: { title: ['The Title field is required.'] } },
        { status: 400, statusText: 'Bad Request' },
      )
    await expect(result).rejects.toThrow('The Title field is required.')
  })

  it('falls back to the HTTP message when the body has none', async () => {
    const http = setupHttp()
    const result = firstValueFrom(TestBed.inject(HttpClient).get('/api/x'))
    http.expectOne('/api/x').flush(null, { status: 500, statusText: 'Server Error' })
    await expect(result).rejects.toThrow(/500/)
  })

  it('tells a missing row from any other failure', async () => {
    const http = setupHttp()
    const fail = (status: number) => {
      const result = firstValueFrom(TestBed.inject(HttpClient).get('/api/x'))
      http.expectOne('/api/x').flush(null, { status, statusText: 'Failed' })
      return result.catch((e: Error) => e) as Promise<Error>
    }
    expect(isNotFound(await fail(404))).toBe(true)
    expect(isNotFound(await fail(500))).toBe(false)
    expect(isNotFound(new Error('Form not found.'))).toBe(false)
    expect(isNotFound(undefined)).toBe(false)
  })
})

describe('apiInterceptor on 401', () => {
  async function signedIn(signed: boolean) {
    const http = setupHttp()
    const auth = TestBed.inject(AuthService)
    const loaded = firstValueFrom(auth.load())
    if (signed) http.expectOne('/api/auth/me').flush({ id: 'u1', email: 'a@example.com' })
    else http.expectOne('/api/auth/me').flush(null, { status: 401, statusText: 'Unauthorized' })
    await loaded
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true)
    const call = (url: string) => {
      const result = firstValueFrom(TestBed.inject(HttpClient).get(url))
      http.expectOne(url).flush(null, { status: 401, statusText: 'Unauthorized' })
      return result.catch((e: Error) => e)
    }
    return { auth, navigate, call }
  }

  it('forgets an ended session and goes to login', async () => {
    const { auth, navigate, call } = await signedIn(true)
    await call('/api/forms')
    expect(auth.user()).toBeNull()
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: '/' } })
  })

  it('leaves auth calls and signed-out pages alone', async () => {
    const signedInCase = await signedIn(true)
    await signedInCase.call('/api/auth/manage/info')
    expect(signedInCase.auth.user()).not.toBeNull()
    expect(signedInCase.navigate).not.toHaveBeenCalled()

    TestBed.resetTestingModule()
    const signedOut = await signedIn(false)
    await signedOut.call('/api/forms')
    expect(signedOut.navigate).not.toHaveBeenCalled()
  })
})
