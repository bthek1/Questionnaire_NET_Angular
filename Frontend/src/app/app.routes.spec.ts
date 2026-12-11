import { provideHttpClient } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { Router, provideRouter, withComponentInputBinding } from '@angular/router'
import { RouterTestingHarness } from '@angular/router/testing'
import { firstValueFrom } from 'rxjs'
import { AuthService } from './api/auth.service'
import { routes } from './app.routes'
import { AccountPage } from './pages/auth/account.page'
import { ForgotPasswordPage } from './pages/auth/forgot-password.page'
import { LoginPage } from './pages/auth/login.page'
import { ResetPasswordPage } from './pages/auth/reset-password.page'
import { RegisterPage } from './pages/auth/register.page'
import { TakePage } from './pages/take/take.page'
import { NewBatteryPage } from './pages/batteries/new.page'
import { NewBatteryTypePage } from './pages/battery-types/new.page'
import { NotFoundPage } from './pages/not-found.page'
import { NewFormTypePage } from './pages/form-types/new.page'
import { ShareLinksPage } from './pages/form-types/share.page'
import { NewFormPage } from './pages/forms/new.page'
import { FormViewPage } from './pages/forms/view.page'
import { ReplayPage } from './pages/forms/replay.page'

// Pages request data when they load. Those requests stay unanswered, because these tests
// check only where the router ends up.
async function landOn(url: string, signedIn = true) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter(routes, withComponentInputBinding()),
      provideHttpClient(),
      provideHttpClientTesting(),
    ],
  })
  const loaded = firstValueFrom(TestBed.inject(AuthService).load())
  const me = TestBed.inject(HttpTestingController).expectOne('/api/auth/me')
  if (signedIn) me.flush({ id: 'u1', email: 'a@example.com' })
  else me.flush(null, { status: 401, statusText: 'Unauthorized' })
  await loaded
  const harness = await RouterTestingHarness.create()
  await harness.navigateByUrl(url)
  return {
    url: TestBed.inject(Router).url,
    page: harness.routeDebugElement?.componentInstance as unknown,
    text: harness.routeNativeElement?.textContent ?? '',
  }
}

describe('app routes', () => {
  it.each([
    ['/', '/form-types'],
    ['/forms/q1', '/forms/q1/results'],
    ['/forms/q1/r9', '/forms/q1/results'],
  ])('redirects %s to %s', async (from, to) => {
    expect((await landOn(from)).url).toBe(to)
  })

  // A literal segment must win over the :id route next to it.
  it.each([
    ['/form-types/new', NewFormTypePage],
    ['/form-types/share', ShareLinksPage],
    ['/forms/new', NewFormPage],
    ['/forms/q1/view', FormViewPage],
    ['/forms/q1/replay', ReplayPage],
    ['/battery-types/new', NewBatteryTypePage],
    ['/batteries/new', NewBatteryPage],
  ])('opens %s on its own page', async (url, page) => {
    const landed = await landOn(url)
    expect(landed.url).toBe(url)
    expect(landed.page).toBeInstanceOf(page)
  })

  it.each(['/form-types', '/forms/q1/results', '/battery-types/b1', '/batteries/new'])(
    'sends a signed-out visitor from %s to login, keeping the page',
    async (url) => {
      const landed = await landOn(url, false)
      expect(landed.url).toBe(`/login?returnUrl=${encodeURIComponent(url)}`)
      expect(landed.page).toBeInstanceOf(LoginPage)
    },
  )

  it('opens the take page and register signed out', async () => {
    expect((await landOn('/take/t1', false)).page).toBeInstanceOf(TakePage)
    TestBed.resetTestingModule()
    expect((await landOn('/register', false)).page).toBeInstanceOf(RegisterPage)
  })

  it.each([
    ['/forgot-password', ForgotPasswordPage],
    ['/reset-password?email=a%40example.com', ResetPasswordPage],
  ])('opens %s signed out and signed in', async (url, page) => {
    expect((await landOn(url, false)).page).toBeInstanceOf(page)
    TestBed.resetTestingModule()
    expect((await landOn(url, true)).page).toBeInstanceOf(page)
  })

  it('keeps the account page for signed-in users', async () => {
    expect((await landOn('/account', false)).url).toBe('/login?returnUrl=%2Faccount')
    TestBed.resetTestingModule()
    expect((await landOn('/account', true)).page).toBeInstanceOf(AccountPage)
  })

  it.each(['/login', '/register'])(
    'sends a signed-in user from %s to the form types',
    async (url) => {
      expect((await landOn(url)).url).toBe('/form-types')
    },
  )

  it('shows Not Found for an unknown URL', async () => {
    const landed = await landOn('/no/such/page')
    expect(landed.page).toBeInstanceOf(NotFoundPage)
    expect(landed.text).toContain('Not Found')
  })
})
