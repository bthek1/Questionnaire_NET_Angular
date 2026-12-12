import { TestBed } from '@angular/core/testing'
import { provideHttpClient } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import {
  provideRouter,
  Router,
  type ActivatedRouteSnapshot,
  type RouterStateSnapshot,
} from '@angular/router'
import { firstValueFrom } from 'rxjs'
import { AuthService } from '@/api/auth.service'
import { authGuard, guestGuard, safeReturnUrl, signedIn } from './auth-guard'

async function setup(signedIn: boolean) {
  TestBed.configureTestingModule({
    providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
  })
  const auth = TestBed.inject(AuthService)
  const loaded = firstValueFrom(auth.load())
  const req = TestBed.inject(HttpTestingController).expectOne('/api/auth/me')
  if (signedIn) req.flush({ id: 'u1', email: 'a@example.com' })
  else req.flush(null, { status: 401, statusText: 'Unauthorized' })
  await loaded
  const run = (guard: typeof authGuard, url = '/forms?x=1') =>
    TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, { url } as RouterStateSnapshot),
    )
  return { run, router: TestBed.inject(Router) }
}

describe('authGuard', () => {
  it('lets a signed-in user through', async () => {
    const { run } = await setup(true)
    expect(run(authGuard)).toBe(true)
  })

  it('sends a signed-out user to login with the page to come back to', async () => {
    const { run, router } = await setup(false)
    expect(router.serializeUrl(run(authGuard) as never)).toBe('/login?returnUrl=%2Fforms%3Fx%3D1')
  })
})

describe('guestGuard', () => {
  it('lets a signed-out user see login', async () => {
    const { run } = await setup(false)
    expect(run(guestGuard)).toBe(true)
  })

  it('sends a signed-in user to the form types', async () => {
    const { run, router } = await setup(true)
    expect(router.serializeUrl(run(guestGuard) as never)).toBe('/form-types')
  })
})

describe('signedIn', () => {
  it('matches a route only with a session', async () => {
    const match = () => TestBed.runInInjectionContext(() => signedIn({}, [], {} as never))
    await setup(false)
    expect(match()).toBe(false)
    TestBed.resetTestingModule()
    await setup(true)
    expect(match()).toBe(true)
  })
})

describe('safeReturnUrl', () => {
  it.each([
    ['/forms/1/results?tab=2', '/forms/1/results?tab=2'],
    [undefined, '/form-types'],
    ['', '/form-types'],
    ['https://evil.example', '/form-types'],
    ['//evil.example/path', '/form-types'],
  ])('maps %s to %s', (url, expected) => {
    expect(safeReturnUrl(url)).toBe(expected)
  })
})
