import { provideHttpClient } from '@angular/common/http'
import {
  HttpTestingController,
  provideHttpClientTesting,
  type TestRequest,
} from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { By } from '@angular/platform-browser'
import { Router, provideRouter, withComponentInputBinding } from '@angular/router'
import { RouterTestingHarness } from '@angular/router/testing'
import { firstValueFrom } from 'rxjs'
import { AuthService } from './api/auth.service'
import { routes } from './app.routes'
import { AppShell } from './layouts/app-shell'
import { AuthLayout } from './layouts/auth-layout'
import { authGuard } from './lib/auth-guard'
import { NewInstancePage } from './pages/instances/new.page'
import { AccountPage } from './pages/auth/account.page'
import { ForgotPasswordPage } from './pages/auth/forgot-password.page'
import { LoginPage } from './pages/auth/login.page'
import { ResetPasswordPage } from './pages/auth/reset-password.page'
import { RegisterPage } from './pages/auth/register.page'
import { OldLinkPage } from './pages/take/old-link.page'
import { TakePage } from './pages/take/take.page'
import { TakeBatteryPage } from './pages/take-battery/take-battery.page'
import { BatteriesListPage } from './pages/batteries/list.page'
import { BatteryDetailPage } from './pages/batteries/detail.page'
import { NewBatteryPage } from './pages/batteries/new.page'
import { BatteryTypeEditPage } from './pages/battery-types/edit.page'
import { BatteryTypesListPage } from './pages/battery-types/list.page'
import { NewBatteryTypePage } from './pages/battery-types/new.page'
import { NotFoundPage } from './pages/not-found.page'
import { BuilderPage } from './pages/form-types/builder.page'
import { NewFormTypePage } from './pages/form-types/new.page'
import { ShareLinksPage } from './pages/form-types/share.page'
import { FormsListPage } from './pages/forms/list.page'
import { NewFormPage } from './pages/forms/new.page'
import { FormViewPage } from './pages/forms/view.page'
import { ReplayPage } from './pages/forms/replay.page'
import { ActivityPage } from './pages/activity/activity.page'
import { HistoryPage } from './pages/history/history.page'
import { BrokerPage } from './pages/broker/broker.page'
import { ArchitecturePage } from './pages/architecture/architecture.page'

// Pages request data when they load. Those requests stay unanswered, because these tests
// check only where the router ends up.
async function landOn(
  url: string,
  signedIn = true,
  /** Answers the question which organisation an old share link belongs to. */
  answerOldLink?: (link: TestRequest) => void,
) {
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
  const harness = await RouterTestingHarness.create()
  const landed = harness.navigateByUrl(url)
  if (answerOldLink) {
    const token = url.split('/').at(-1)
    const http = TestBed.inject(HttpTestingController)
    answerOldLink(await vi.waitFor(() => http.expectOne(`/api/share-links/${token}`)))
  }
  await landed
  // The harness holds the layout; the page is the component of the deepest route.
  let route = TestBed.inject(Router).routerState.root
  while (route.firstChild) route = route.firstChild
  const page = route.component
    ? harness.fixture.debugElement.query(By.directive(route.component))
    : null
  return {
    url: TestBed.inject(Router).url,
    layout: harness.routeDebugElement?.componentInstance as unknown,
    page: page?.componentInstance as unknown,
    text: (page?.nativeElement as HTMLElement | undefined)?.textContent ?? '',
  }
}

describe('app routes', () => {
  it.each([
    ['/', '/form-types'],
    ['/browse', '/forms'],
    ['/browse/q1', '/forms'],
    ['/instances/forms?search=a&page=2', '/forms?search=a&page=2'],
    ['/instances/batteries', '/batteries'],
    ['/instances/forms/new', '/forms/new'],
    ['/instances/batteries/new', '/batteries/new'],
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

  it.each([
    ['/form-types/t1/json', BuilderPage],
    ['/battery-types', BatteryTypesListPage],
    ['/battery-types/b1', BatteryTypeEditPage],
    ['/batteries/b1', BatteryDetailPage],
  ])('opens %s signed in', async (url, page) => {
    const landed = await landOn(url)
    expect(landed.url).toBe(url)
    expect(landed.page).toBeInstanceOf(page)
  })

  it.each([
    '/form-types',
    '/form-types/t1/json',
    '/battery-types',
    '/forms/q1/results',
    '/battery-types/b1',
    '/batteries/b1',
    '/activity',
    '/history',
    '/broker',
    '/architecture',
  ])('sends a signed-out visitor from %s to login, keeping the page', async (url) => {
    const landed = await landOn(url, false)
    expect(landed.url).toBe(`/login?returnUrl=${encodeURIComponent(url)}`)
    expect(landed.page).toBeInstanceOf(LoginPage)
  })

  it('starts a signed-out visitor at the public forms', async () => {
    expect((await landOn('/', false)).url).toBe('/forms')
  })

  it.each([
    ['/o/org/forms', FormsListPage],
    ['/o/org/forms/new', NewInstancePage],
    ['/o/org/batteries', BatteriesListPage],
    ['/o/org/batteries/new', NewInstancePage],
    ['/o/org/take/t1', TakePage],
    ['/o/org/take-battery/b1', TakeBatteryPage],
  ])('opens %s signed out and signed in', async (url, page) => {
    for (const signedIn of [false, true]) {
      const landed = await landOn(url, signedIn)
      expect(landed.url).toBe(url)
      expect(landed.page).toBeInstanceOf(page)
      TestBed.resetTestingModule()
    }
  })

  // One URL for both: NewInstancePage takes any public type, the other pages only own types.
  it.each([
    ['/forms', FormsListPage, FormsListPage],
    ['/forms/new', NewInstancePage, NewFormPage],
    ['/batteries', BatteriesListPage, BatteriesListPage],
    ['/batteries/new', NewInstancePage, NewBatteryPage],
  ])('opens %s for a visitor and for an owner', async (url, visitorPage, ownerPage) => {
    const visitor = await landOn(url, false)
    expect(visitor.url).toBe(url)
    expect(visitor.page).toBeInstanceOf(visitorPage)
    TestBed.resetTestingModule()
    expect((await landOn(url)).page).toBeInstanceOf(ownerPage)
  })

  it('opens the form list at the root of a public page', async () => {
    expect((await landOn('/o/org', false)).url).toBe('/o/org/forms')
  })

  it.each([
    ['/take/t1', '/o/org/take/t1', TakePage],
    ['/take-battery/b1', '/o/org/take-battery/b1', TakeBatteryPage],
  ])('sends the old link %s to %s', async (from, to, page) => {
    const landed = await landOn(from, false, (link) => link.flush({ tenantId: 'org' }))
    expect(landed.url).toBe(to)
    expect(landed.page).toBeInstanceOf(page)
  })

  it.each([
    ['/take/t1', 'Form not found.'],
    ['/take-battery/b1', 'Battery not found.'],
  ])('says so when the old link %s leads nowhere', async (url, message) => {
    const landed = await landOn(url, false, (link) =>
      link.flush(null, { status: 404, statusText: 'Not Found' }),
    )
    expect(landed.url).toBe(url)
    expect(landed.page).toBeInstanceOf(OldLinkPage)
    expect(landed.text).toContain(message)
    expect(landed.text).toContain('sign in')
  })

  // Every other route must be reachable only with a session.
  it('guards every route that is not on the public list', () => {
    const isPublic = [
      'login',
      'register',
      'forgot-password',
      'reset-password',
      'forms',
      'batteries',
      'o/:tenant',
      'take/:token',
      'take-battery/:token',
      '**',
    ]
    // A layout route (path '', a component and children) only wraps its children.
    const flat = routes.flatMap((r) => (r.path === '' && r.children ? r.children : [r]))
    const open = flat.filter(
      (r) => !r.canActivate?.includes(authGuard) && !r.canMatch && !r.redirectTo,
    )
    expect(open.map((r) => r.path).filter((p) => !isPublic.includes(p!))).toEqual([])
  })

  it.each([
    ['/login', false, AuthLayout],
    ['/register', false, AuthLayout],
    ['/forgot-password', true, AuthLayout],
    ['/reset-password', true, AuthLayout],
    ['/forms', false, AppShell],
    ['/form-types', true, AppShell],
    ['/account', true, AppShell],
    ['/o/acme/take/t1', false, AppShell],
    ['/no/such/page', false, AppShell],
  ])('renders %s (signed in: %s) in its layout', async (url, signedIn, layout) => {
    expect((await landOn(url, signedIn)).layout).toBeInstanceOf(layout)
  })

  it('opens register signed out', async () => {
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

  it('opens the activity page signed in', async () => {
    const landed = await landOn('/activity')
    expect(landed.url).toBe('/activity')
    expect(landed.page).toBeInstanceOf(ActivityPage)
  })

  it('opens the change history signed in', async () => {
    expect((await landOn('/history')).page).toBeInstanceOf(HistoryPage)
  })

  it('opens the RabbitMQ page signed in', async () => {
    expect((await landOn('/broker')).page).toBeInstanceOf(BrokerPage)
  })

  it('opens the architecture page signed in', async () => {
    expect((await landOn('/architecture')).page).toBeInstanceOf(ArchitecturePage)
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
