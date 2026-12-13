import { ShareLinksPage } from './share.page'
import { makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

describe('ShareLinksPage', () => {
  it('shows a skeleton while loading', async () => {
    const { fixture, http } = await renderPage(ShareLinksPage)
    expect((fixture.nativeElement as HTMLElement).querySelector('app-skeleton')).not.toBeNull()
    http.match(() => true)
  })

  it('shows the empty state', async () => {
    const { respond, text } = await renderPage(ShareLinksPage)
    await respond('GET', '/form-types/options', [])
    expect(text()).toContain('No forms yet.')
  })

  it('lists one respondent URL per type', async () => {
    const { respond, text, fixture } = await renderPage(ShareLinksPage, {}, [], true)
    await respond('GET', '/form-types/options', [
      makeType({ id: 'a1', title: 'Alpha' }),
      makeType({ id: 'b2', title: 'Beta' }),
    ])
    expect(text()).toContain('Alpha')
    expect(text()).toContain('Beta')
    const links = [...(fixture.nativeElement as HTMLElement).querySelectorAll('a[target=_blank]')]
    // Pins the current URLs, including the known type-id bug (see share.page.ts).
    expect(links.map((a) => a.getAttribute('href'))).toEqual([
      `${window.location.origin}/o/org/take/a1`,
      `${window.location.origin}/o/org/take/b2`,
    ])
  })
})
