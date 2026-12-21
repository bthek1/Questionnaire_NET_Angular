import { provideHttpClient } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { provideRouter, Router, withComponentInputBinding } from '@angular/router'
import { RouterTestingHarness } from '@angular/router/testing'
import { firstValueFrom } from 'rxjs'
import { AuthService } from '@shared/api/auth.service'
import { FullPageNavigation } from '@shared/lib/sign-in'
import { routes } from './app.routes'
import { ForgotPasswordPage } from './pages/forgot-password.page'
import { LoginPage } from './pages/login.page'
import { RegisterPage } from './pages/register.page'
import { ResetPasswordPage } from './pages/reset-password.page'

// Page requests stay unanswered: these tests check only where the router ends up.
async function landOn(url: string, signedIn = false) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter(routes, withComponentInputBinding()),
      provideHttpClient(),
      provideHttpClientTesting(),
    ],
  })
  const loaded = firstValueFrom(TestBed.inject(AuthService).load())
  const me = TestBed.inject(HttpTestingController).expectOne('/api/auth/token')
  if (signedIn) me.flush({ user: { id: 'u1', email: 'a@example.com' } })
  else me.flush(null, { status: 401, statusText: 'Unauthorized' })
  await loaded
  const assign = vi.spyOn(TestBed.inject(FullPageNavigation), 'assign').mockReturnValue()
  const harness = await RouterTestingHarness.create()
  await harness.navigateByUrl(url)
  return {
    url: TestBed.inject(Router).url,
    page: harness.routeDebugElement?.componentInstance as unknown,
    left: assign.mock.calls.at(-1)?.[0],
  }
}

describe('auth app routes', () => {
  it.each([
    ['/login', LoginPage],
    ['/register', RegisterPage],
    ['/forgot-password', ForgotPasswordPage],
    ['/reset-password?email=a%40example.com', ResetPasswordPage],
  ])('opens %s signed out', async (url, page) => {
    expect((await landOn(url)).page).toBeInstanceOf(page)
  })

  it.each(['/', '/no/such/page'])('sends %s to login', async (url) => {
    expect((await landOn(url)).url).toBe('/login')
  })

  it.each(['/login', '/register'])(
    'sends a signed-in user from %s to the form types in the Forms app',
    async (url) => {
      const landed = await landOn(url, true)
      expect(landed.left).toBe('/form-types')
      expect(landed.page).toBeUndefined()
    },
  )

  it.each([
    ['/forgot-password', ForgotPasswordPage],
    ['/reset-password', ResetPasswordPage],
  ])('opens %s signed in too', async (url, page) => {
    const landed = await landOn(url, true)
    expect(landed.page).toBeInstanceOf(page)
    expect(landed.left).toBeUndefined()
  })
})
