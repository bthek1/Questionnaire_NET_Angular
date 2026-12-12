import { provideHttpClient, withInterceptors } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { Component } from '@angular/core'
import { provideRouter, Router } from '@angular/router'
import { firstValueFrom } from 'rxjs'
import { AuthService } from './api/auth.service'
import { apiInterceptor } from './api/http'
import { App } from './app'

@Component({ template: '' })
class Blank {}

async function render(signedIn: boolean, url = '/browse', allowRegistration = true) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: '**', component: Blank }]),
      provideHttpClient(withInterceptors([apiInterceptor])),
      provideHttpClientTesting(),
    ],
  })
  const http = TestBed.inject(HttpTestingController)
  const loaded = firstValueFrom(TestBed.inject(AuthService).load())
  const me = http.expectOne('/api/auth/me')
  if (signedIn) me.flush({ id: 'u1', email: 'ada@example.com' })
  else me.flush(null, { status: 401, statusText: 'Unauthorized' })
  await loaded
  const fixture = TestBed.createComponent(App)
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
  }
}

describe('App header', () => {
  it('shows the owner links, the email and Sign out when signed in', async () => {
    const { el, header } = await render(true)
    expect(header()).toContain('Form Types')
    expect(header()).toContain('Activity')
    expect(header()).toContain('Batteries')
    expect(header()).toContain('Open Forms')
    expect(el.querySelector('[data-testid=signed-in-email]')!.textContent).toBe('ada@example.com')
    expect(header()).toContain('Sign out')
  })

  it('gives a signed-out visitor the open forms, sign in and create account', async () => {
    const { el, header } = await render(false)
    const links = [...el.querySelectorAll('header nav a')].slice(1)
    expect(links.map((a) => [a.textContent?.trim(), a.getAttribute('href')])).toEqual([
      ['Open Forms', '/browse'],
      ['Create account', '/register'],
      ['Sign in', '/login'],
    ])
    expect(header()).not.toContain('Form Types')
    expect(header()).not.toContain('Sign out')
  })

  it('hides Create account when registration is off', async () => {
    const { header } = await render(false, '/browse', false)
    expect(header()).toContain('Sign in')
    expect(header()).not.toContain('Create account')
  })

  it.each(['/take/t1', '/take-battery/b1'])(
    'shows only the logo to a respondent on %s',
    async (url) => {
      const { el } = await render(false, url)
      expect(el.querySelectorAll('header nav a')).toHaveLength(1)
    },
  )

  it('signs out and goes to the open forms', async () => {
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
    expect(navigate).toHaveBeenCalledWith(['/browse'])
    expect(header()).not.toContain('Sign out')
  })
})
