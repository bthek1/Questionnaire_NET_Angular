import { Component } from '@angular/core'
import { TestBed } from '@angular/core/testing'
import { provideRouter, Router } from '@angular/router'
import { AuthLayout } from './auth-layout'

@Component({ template: '<p data-testid="page">page</p>' })
class Page {}

async function render() {
  TestBed.configureTestingModule({ providers: [provideRouter([{ path: '**', component: Page }])] })
  const fixture = TestBed.createComponent(AuthLayout)
  await TestBed.inject(Router).navigateByUrl('/login')
  await fixture.whenStable()
  fixture.detectChanges()
  return fixture.nativeElement as HTMLElement
}

describe('AuthLayout', () => {
  it('shows the page without the app sidebar or account menu', async () => {
    const el = await render()
    expect(el.querySelector('[data-testid=page]')).not.toBeNull()
    expect(el.querySelector('#sidebar')).toBeNull()
    expect(el.textContent).not.toContain('Sign out')
  })

  it('links the logo home and offers the public forms', async () => {
    const el = await render()
    expect(el.querySelector('[data-testid=auth-logo]')!.getAttribute('href')).toBe('/')
    const browse = [...el.querySelectorAll('a')].find(
      (a) => a.textContent?.trim() === 'Browse public forms',
    )
    expect(browse!.getAttribute('href')).toBe('/forms')
  })
})
