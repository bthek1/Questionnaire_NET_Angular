import { AuthService } from '@shared/api/auth.service'
import { renderPage } from '@/testing/page'
import { TestBed } from '@angular/core/testing'
import { OrganisationSection } from './organisation-section'

async function render() {
  const page = await renderPage(OrganisationSection)
  const el = page.fixture.nativeElement as HTMLElement
  return {
    ...page,
    el,
    input: () => el.querySelector<HTMLInputElement>('#organisation')!,
    rename: async (name: string) => {
      const input = el.querySelector<HTMLInputElement>('#organisation')!
      input.value = name
      input.dispatchEvent(new Event('input'))
      await page.settle()
      el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
      await page.settle()
    },
  }
}

const ada = { name: 'ada@example.com', users: [{ id: 'u1', email: 'ada@example.com' }] }

describe('OrganisationSection', () => {
  it('links to the public page', async () => {
    const page = await renderPage(OrganisationSection, {}, [], true)
    await page.respond('GET', '/auth/tenant', ada)
    const url = `${location.origin}/o/org/forms`
    const link = page.fixture.nativeElement.querySelector('[data-testid=public-page]')
    expect([link.getAttribute('href'), link.textContent]).toEqual([url, url])
    expect(page.button('Copy Link')).toHaveLength(1)
  })

  it('shows the name and every user', async () => {
    const page = await render()
    expect(page.el.querySelector('.animate-pulse')).not.toBeNull()
    await page.respond('GET', '/auth/tenant', {
      name: 'Acme',
      users: [
        { id: 'u1', email: 'ada@x.com' },
        { id: 'u2', email: 'ben@x.com' },
      ],
    })
    expect(page.input().value).toBe('Acme')
    const users = page.el.querySelectorAll('[data-testid=organisation-users] li')
    expect([...users].map((li) => li.textContent)).toEqual(['ada@x.com', 'ben@x.com'])
  })

  it('renames, and the session gets the new name', async () => {
    const page = await render()
    const auth = TestBed.inject(AuthService)
    auth.load().subscribe()
    page.http
      .expectOne('/api/auth/token')
      .flush({ user: { id: 'u1', email: 'ada@example.com', tenantName: 'ada@example.com' } })
    await page.respond('GET', '/auth/tenant', ada)
    await page.rename(' Acme ')
    const req = await page.respond('PATCH', '/auth/tenant', { ...ada, name: 'Acme' })
    expect(req.body).toEqual({ name: ' Acme ' })
    expect(page.input().value).toBe('Acme')
    expect(page.el.querySelector('[role=status]')!.textContent).toContain('Organisation renamed.')
    expect(auth.user()).toMatchObject({ email: 'ada@example.com', tenantName: 'Acme' })
  })

  it('checks the name before sending', async () => {
    const page = await render()
    await page.respond('GET', '/auth/tenant', ada)
    await page.rename('')
    expect(page.text()).toContain('Enter a name.')
    await page.rename('x'.repeat(257))
    expect(page.text()).toContain('Use at most 256 characters.')
    page.http.verify()
  })

  it('shows why a rename failed and keeps what was typed', async () => {
    const page = await render()
    await page.respond('GET', '/auth/tenant', ada)
    await page.rename('Acme')
    await page.respond('PATCH', '/auth/tenant', 500)
    expect(page.el.querySelector('[role=alert]')).not.toBeNull()
    expect(page.input().value).toBe('Acme')
  })

  it('says when the organisation cannot be loaded', async () => {
    const page = await render()
    await page.respond('GET', '/auth/tenant', 500)
    expect(page.text()).toContain('Could not load your organisation.')
  })
})
