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
import { AuthService } from '@shared/api/auth.service'
import { FullPageNavigation } from '@shared/lib/sign-in'
import { authGuard, leaveForAuthApp } from './auth-guard'

async function setup(signedIn: boolean) {
  TestBed.configureTestingModule({
    providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
  })
  const auth = TestBed.inject(AuthService)
  const loaded = firstValueFrom(auth.load())
  const req = TestBed.inject(HttpTestingController).expectOne('/api/auth/token')
  if (signedIn) req.flush({ user: { id: 'u1', email: 'a@example.com' } })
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

describe('leaveForAuthApp', () => {
  it('loads the same path and query in the auth app, and stays put', async () => {
    const { run } = await setup(false)
    const assign = vi.spyOn(TestBed.inject(FullPageNavigation), 'assign').mockReturnValue()
    expect(run(leaveForAuthApp, '/login?returnUrl=%2Factivity')).toBe(false)
    expect(assign).toHaveBeenCalledWith('/auth/login?returnUrl=%2Factivity')
  })
})
