import { NotFoundHint } from './not-found-hint'
import { renderPage } from '@/testing/page'

describe('NotFoundHint', () => {
  it('offers signing in to a signed-out reader, and comes back to the link', async () => {
    const { text, button } = await renderPage(NotFoundHint, { kind: 'battery' })
    expect(text()).toContain('the battery has been removed or is private')
    expect(button('sign in')[0].getAttribute('href')).toBe('/login?returnUrl=%2F')
  })

  it('does not ask a signed-in user to sign in', async () => {
    const { text, fixture } = await renderPage(NotFoundHint, { kind: 'form' }, [], true)
    expect(text()).toContain('the form has been removed or is private')
    expect((fixture.nativeElement as HTMLElement).querySelector('a')).toBeNull()
  })
})
