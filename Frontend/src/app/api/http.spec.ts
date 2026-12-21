import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { Component } from '@angular/core'
import { TestBed } from '@angular/core/testing'
import { provideRouter, Router } from '@angular/router'
import { authGuard } from '@/lib/auth-guard'
import { firstValueFrom } from 'rxjs'
import { AuthService } from '@shared/api/auth.service'
import { apiInterceptor, isNotFound, OrganisationSetup } from './http'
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
    if (signed)
      http.expectOne('/api/auth/token').flush({ user: { id: 'u1', email: 'a@example.com' } })
    else http.expectOne('/api/auth/token').flush(null, { status: 401, statusText: 'Unauthorized' })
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

  it('goes to login when the session ended on the account page', async () => {
    for (const url of ['/api/auth/manage/info', '/api/auth/tenant']) {
      const { auth, navigate, call } = await signedIn(true)
      await call(url)
      expect(auth.user()).toBeNull()
      expect(navigate).toHaveBeenCalledOnce()
      TestBed.resetTestingModule()
    }
  })

  it('leaves session calls and signed-out pages alone', async () => {
    const signedInCase = await signedIn(true)
    await signedInCase.call('/api/auth/login?useCookies=true')
    await signedInCase.call('/api/auth/me')
    await signedInCase.call('/api/auth/token')
    expect(signedInCase.auth.user()).not.toBeNull()
    expect(signedInCase.navigate).not.toHaveBeenCalled()

    TestBed.resetTestingModule()
    const signedOut = await signedIn(false)
    await signedOut.call('/api/forms')
    expect(signedOut.navigate).not.toHaveBeenCalled()
  })
})

describe('apiInterceptor when the access token expired', () => {
  @Component({ template: '' })
  class Blank {}

  const expired = { type: '/problems/session-expired', detail: 'Your session has expired.' }
  const unauthorized = { status: 401, statusText: 'Unauthorized' }
  const user = { id: 'u1', email: 'a@example.com' }

  async function setup(url = '/forms/f1/results') {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'forms/:id/results', canActivate: [authGuard], component: Blank },
          { path: 'o/:tenant/forms', component: Blank },
        ]),
        provideHttpClient(withInterceptors([apiInterceptor])),
        provideHttpClientTesting(),
      ],
    })
    const http = TestBed.inject(HttpTestingController)
    const auth = TestBed.inject(AuthService)
    const loaded = firstValueFrom(auth.load())
    http.expectOne('/api/auth/token').flush({ user })
    await loaded
    const router = TestBed.inject(Router)
    await router.navigateByUrl(url)
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true)
    const get = (path: string) =>
      firstValueFrom(TestBed.inject(HttpClient).get(path)).catch((e: Error) => e)
    return { http, auth, navigate, get }
  }

  it('renews once for every request that failed at the same time, and sends them again', async () => {
    const { http, auth, navigate, get } = await setup()
    const urls = Array.from({ length: 10 }, (_, i) => `/api/x/${i}`)
    const results = urls.map(get)
    for (const url of urls) http.expectOne(url).flush(expired, unauthorized)

    http.expectOne('/api/auth/token').flush({ user })
    for (const url of urls) http.expectOne(url).flush({ url })

    expect(await Promise.all(results)).toEqual(urls.map((url) => ({ url })))
    expect(auth.user()).toEqual(user)
    expect(navigate).not.toHaveBeenCalled()
  })

  it('goes to login from an owner page when the session has ended', async () => {
    const { http, auth, navigate, get } = await setup()
    const result = get('/api/forms/f1')
    http.expectOne('/api/forms/f1').flush(expired, unauthorized)
    http.expectOne('/api/auth/token').flush({ detail: 'Your session has ended.' }, unauthorized)

    expect(await result).toHaveProperty('message', 'Your session has expired.')
    http.expectNone('/api/forms/f1')
    expect(auth.user()).toBeNull()
    expect(navigate).toHaveBeenCalledExactlyOnceWith(['/login'], {
      queryParams: { returnUrl: '/forms/f1/results' },
    })
  })

  it('goes on as a visitor on a public page when the session has ended', async () => {
    const { http, auth, navigate, get } = await setup('/o/org/forms')
    const result = get('/api/tenants/org/forms')
    http.expectOne('/api/tenants/org/forms').flush(expired, unauthorized)
    http.expectOne('/api/auth/token').flush({ detail: 'Your session has ended.' }, unauthorized)
    http.expectOne('/api/tenants/org/forms').flush({ items: [] })

    expect(await result).toEqual({ items: [] })
    expect(auth.user()).toBeNull()
    expect(navigate).not.toHaveBeenCalled()
  })

  it('keeps the session and shows the error when the auth side does not answer', async () => {
    const { http, auth, navigate, get } = await setup()
    const result = get('/api/forms/f1')
    http.expectOne('/api/forms/f1').flush(expired, unauthorized)
    http
      .expectOne('/api/auth/token')
      .flush({ detail: 'Bad gateway.' }, { status: 502, statusText: 'Bad Gateway' })

    expect(await result).toHaveProperty('message', 'Bad gateway.')
    http.expectNone('/api/forms/f1')
    expect(auth.user()).toEqual(user)
    expect(navigate).not.toHaveBeenCalled()
  })

  it('renews only once for one request', async () => {
    const { http, get } = await setup()
    const result = get('/api/forms/f1')
    http.expectOne('/api/forms/f1').flush(expired, unauthorized)
    http.expectOne('/api/auth/token').flush({ user })
    http.expectOne('/api/forms/f1').flush(expired, unauthorized)

    expect(await result).toHaveProperty('message', 'Your session has expired.')
    http.expectNone('/api/auth/token')
  })
})

describe('apiInterceptor while an organisation is set up', () => {
  const settingUp = { type: '/problems/setting-up', detail: 'The organisation is being set up.' }
  const unavailable = { status: 503, statusText: 'Service Unavailable' }

  beforeEach(() => vi.useFakeTimers())
  afterEach(() => vi.useRealTimers())

  it('sends the request again until the database is ready', async () => {
    const http = setupHttp()
    const setup = TestBed.inject(OrganisationSetup)
    const result = firstValueFrom(TestBed.inject(HttpClient).post('/api/x', { title: 'a' }))
    expect(setup.waiting()).toBe(false)

    for (let i = 0; i < 2; i++) {
      http.expectOne('/api/x').flush(settingUp, unavailable)
      expect(setup.waiting()).toBe(true)
      http.expectNone('/api/x')
      vi.advanceTimersByTime(1000)
    }
    const last = http.expectOne('/api/x')
    expect(last.request.body).toEqual({ title: 'a' })
    last.flush({ id: 1 })

    expect(await result).toEqual({ id: 1 })
    expect(setup.waiting()).toBe(false)
  })

  it('gives up after 30 s with the message of the server', async () => {
    const http = setupHttp()
    const setup = TestBed.inject(OrganisationSetup)
    const result = firstValueFrom(TestBed.inject(HttpClient).get('/api/x'))
    const failed = expect(result).rejects.toThrow('The organisation is being set up.')

    for (let i = 0; i < 30; i++) {
      http.expectOne('/api/x').flush(settingUp, unavailable)
      vi.advanceTimersByTime(1000)
    }
    http.expectOne('/api/x').flush(settingUp, unavailable)

    await failed
    expect(setup.waiting()).toBe(false)
  })

  it('does not repeat any other 503', async () => {
    const http = setupHttp()
    const result = firstValueFrom(TestBed.inject(HttpClient).get('/api/x'))
    http.expectOne('/api/x').flush({ detail: 'RabbitMQ does not answer.' }, unavailable)
    await expect(result).rejects.toThrow('RabbitMQ does not answer.')
    expect(TestBed.inject(OrganisationSetup).waiting()).toBe(false)
  })
})
