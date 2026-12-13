import { renderPage } from '@/testing/page'
import { ArchitecturePage } from './architecture.page'

async function render() {
  const { fixture, settle } = await renderPage(ArchitecturePage)
  return { el: fixture.nativeElement as HTMLElement, settle }
}

describe('ArchitecturePage', () => {
  it('shows the diagram and links to the same file', async () => {
    const { el } = await render()
    const src = el.querySelector('img')!.getAttribute('src')
    expect(src).toMatch(/architecture.*\.svg$/)
    expect(el.querySelector('a')!.getAttribute('href')).toBe(src)
  })

  it('switches between fitted and full size', async () => {
    const { el, settle } = await render()
    const button = el.querySelector('button')!
    const img = el.querySelector('img')!
    expect(img.classList).toContain('w-full')
    button.click()
    await settle()
    expect(img.classList).toContain('max-w-none')
    expect(button.getAttribute('aria-pressed')).toBe('true')
    button.click()
    await settle()
    expect(img.classList).toContain('w-full')
  })

  it('says so when the diagram does not load', async () => {
    const { el, settle } = await render()
    el.querySelector('img')!.dispatchEvent(new Event('error'))
    await settle()
    expect(el.querySelector('[role=alert]')!.textContent).toContain('could not be loaded')
    expect(el.querySelector('img')).toBeNull()
  })
})
