import { provideHttpClient, withInterceptors } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { provideRouter, Router } from '@angular/router'
import { firstValueFrom } from 'rxjs'
import { AuthService } from './api/auth.service'
import { apiInterceptor } from './api/http'
import { App } from './app'

async function render(signedIn: boolean) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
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
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true)
  const fixture = TestBed.createComponent(App)
  fixture.detectChanges()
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
    expect(el.querySelector('[data-testid=signed-in-email]')!.textContent).toBe('ada@example.com')
    expect(header()).toContain('Sign out')
  })

  it('shows only the logo to a signed-out visitor, such as a respondent', async () => {
    const { header } = await render(false)
    expect(header()).not.toContain('Form Types')
    expect(header()).not.toContain('Sign out')
  })

  it('signs out and goes to login', async () => {
    const { el, http, navigate, fixture, header } = await render(true)
    const signOut = [...el.querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === 'Sign out',
    )!
    signOut.click()
    http
      .expectOne({ method: 'POST', url: '/api/auth/logout' })
      .flush(null, { status: 204, statusText: 'No Content' })
    await fixture.whenStable()
    fixture.detectChanges()
    expect(navigate).toHaveBeenCalledWith(['/login'])
    expect(header()).not.toContain('Sign out')
  })
})
