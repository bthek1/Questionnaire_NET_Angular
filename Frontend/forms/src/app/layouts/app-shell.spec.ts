import { provideHttpClient, withInterceptors } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { Component } from '@angular/core'
import { provideRouter, Router } from '@angular/router'
import { firstValueFrom } from 'rxjs'
import { AuthService } from '@shared/api/auth.service'
import { apiInterceptor, OrganisationSetup } from '@/api/http'
import { AppShell } from './app-shell'

@Component({ template: '' })
class Blank {}

async function render(
  signedIn: boolean,
  url = '/forms',
  allowRegistration = true,
  canSeeBroker = false,
  tenantName = 'ada@example.com',
) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: '**', component: Blank }]),
      provideHttpClient(withInterceptors([apiInterceptor])),
      provideHttpClientTesting(),
    ],
  })
  const http = TestBed.inject(HttpTestingController)
  const loaded = firstValueFrom(TestBed.inject(AuthService).load())
  const me = http.expectOne('/api/auth/token')
  if (signedIn) me.flush({ user: { id: 'u1', email: 'ada@example.com', tenantName, canSeeBroker } })
  else me.flush(null, { status: 401, statusText: 'Unauthorized' })
  await loaded
  const fixture = TestBed.createComponent(AppShell)
  const router = TestBed.inject(Router)
  await router.navigateByUrl(url)
  fixture.detectChanges()
  for (const config of http.match('/api/auth/config')) config.flush({ allowRegistration })
  await fixture.whenStable()
  fixture.detectChanges()
  const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true)
  const el = fixture.nativeElement as HTMLElement
  return {
    http,
    navigate,
    fixture,
    el,
    header: () => el.querySelector('header')!.textContent ?? '',
    sidebar: () => el.querySelector('#sidebar')?.textContent ?? '',
  }
}

describe('AppShell header and sidebar', () => {
  it('shows the owner links in the sidebar, and only the email and Sign out in the header', async () => {
    const { el, header, sidebar } = await render(true)
    const links = [...el.querySelectorAll('#sidebar a')].map((a) => a.textContent?.trim())
    expect(links).toEqual([
      'Form Types',
      'Forms',
      'Battery Types',
      'Batteries',
      'Activity',
      'History',
      'Architecture',
    ])
    expect(el.querySelector('#sidebar [aria-current=page]')!.textContent).toBe('Forms')
    expect(header()).not.toContain('Forms')
    expect(sidebar()).not.toContain('Sign out')
    expect(el.querySelector('[data-testid=signed-in-email]')!.textContent).toBe('ada@example.com')
    expect(header()).toContain('Sign out')
  })

  it('shows the organisation once it has a name of its own', async () => {
    const name = (el: HTMLElement) => el.querySelector('[data-testid=tenant-name]')?.textContent
    expect(name((await render(true)).el)).toBeUndefined()
    TestBed.resetTestingModule()
    expect(name((await render(true, '/forms', true, false, 'Acme')).el)).toBe('Acme')
  })

  it('links to the RabbitMQ page only for an account that may see it', async () => {
    expect((await render(true)).sidebar()).not.toContain('RabbitMQ')
    TestBed.resetTestingModule()
    expect((await render(true, '/forms', true, true)).sidebar()).toContain('RabbitMQ')
  })

  it('gives a visitor of a public page its lists, sign in and create account', async () => {
    const { el, header } = await render(false, '/o/org/forms?page=2')
    const links = [...el.querySelectorAll('#sidebar a')]
    expect(links.map((a) => [a.textContent?.trim(), a.getAttribute('href')])).toEqual([
      ['Forms', '/o/org/forms'],
      ['Batteries', '/o/org/batteries'],
      ['Create account', '/register'],
      ['Sign in', '/login'],
    ])
    expect(el.querySelectorAll('header a')).toHaveLength(1)
    expect(header()).not.toContain('Sign out')
  })

  it('links to the lists of every organisation signed out elsewhere', async () => {
    const { el } = await render(false, '/login')
    const links = [...el.querySelectorAll('#sidebar a')].map((a) => a.getAttribute('href'))
    expect(links).toEqual(['/forms', '/batteries', '/register', '/login'])
  })

  it('hides Create account when registration is off', async () => {
    const { sidebar } = await render(false, '/forms', false)
    expect(sidebar()).toContain('Sign in')
    expect(sidebar()).not.toContain('Create account')
  })

  it.each(['/take/t1', '/o/org/take/t1', '/o/org/take-battery/b1'])(
    'shows only the logo to a respondent on %s',
    async (url) => {
      const { el } = await render(false, url)
      expect(el.querySelectorAll('header a')).toHaveLength(1)
      expect(el.querySelector('header button')).toBeNull()
      expect(el.querySelector('#sidebar')).toBeNull()
    },
  )

  it('opens the sidebar as a drawer and closes it on Escape, the backdrop or a link', async () => {
    const { el, fixture } = await render(true)
    document.body.append(el)
    const menu = el.querySelector<HTMLElement>('[aria-controls=sidebar]')!
    const expanded = () => {
      fixture.detectChanges()
      return menu.getAttribute('aria-expanded')
    }
    const closers = [
      () => menu.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })),
      () => el.querySelector<HTMLElement>('[aria-label="Close menu"]')!.click(),
      () => el.querySelector<HTMLElement>('#sidebar a')!.click(),
    ]
    expect(expanded()).toBe('false')
    for (const close of closers) {
      menu.click()
      expect(expanded()).toBe('true')
      close()
      expect(expanded()).toBe('false')
    }
    el.remove()
  })

  it('signs out and goes to the login page', async () => {
    const { el, http, navigate, fixture, header } = await render(true)
    const signOut = [...el.querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === 'Sign out',
    )!
    signOut.click()
    http
      .expectOne({ method: 'POST', url: '/api/auth/logout' })
      .flush(null, { status: 204, statusText: 'No Content' })
    await new Promise((resolve) => setTimeout(resolve))
    fixture.detectChanges()
    // The visitor links ask whether registration is on.
    http.expectOne('/api/auth/config').flush({ allowRegistration: true })
    await fixture.whenStable()
    fixture.detectChanges()
    expect(navigate).toHaveBeenCalledWith(['/login'])
    expect(header()).not.toContain('Sign out')
  })

  it('says that the organisation is being set up while a request waits for it', async () => {
    const { fixture, el } = await render(true)
    const message = () => el.querySelector('[data-testid=setting-up]')?.textContent?.trim()
    expect(message()).toBeUndefined()

    TestBed.inject(OrganisationSetup).change(1)
    fixture.detectChanges()
    expect(message()).toBe('Setting up your organisation. This takes a few seconds.')

    TestBed.inject(OrganisationSetup).change(-1)
    fixture.detectChanges()
    expect(message()).toBeUndefined()
  })
})
