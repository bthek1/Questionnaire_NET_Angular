import type { Type } from '@angular/core'
import { TestBed } from '@angular/core/testing'
import { ConfirmDialog } from './confirm-dialog'
import { CopyButton } from './copy-button'

function render<T>(component: Type<T>, inputs: Record<string, unknown>) {
  const fixture = TestBed.createComponent(component)
  for (const [key, value] of Object.entries(inputs)) fixture.componentRef.setInput(key, value)
  fixture.detectChanges()
  const el = fixture.nativeElement as HTMLElement
  const button = (label: string) =>
    [...el.querySelectorAll('button')].find((b) => b.textContent?.trim() === label)
  return { fixture, el, button }
}

const flush = async () => {
  await new Promise((resolve) => setTimeout(resolve))
  TestBed.tick()
}

describe('CopyButton', () => {
  const clipboard = Object.getOwnPropertyDescriptor(navigator, 'clipboard')
  afterEach(() => {
    if (clipboard) Object.defineProperty(navigator, 'clipboard', clipboard)
    else delete (navigator as { clipboard?: unknown }).clipboard
    vi.useRealTimers()
  })

  function stubClipboard(writeText: (text: string) => Promise<void>) {
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
  }

  it('copies the take URL built from the id and shows Copied!', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    stubClipboard(writeText)
    const { button, el } = render(CopyButton, { id: 'tok-1' })

    button('Copy link')!.click()
    await flush()

    expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/take/tok-1`)
    expect(el.textContent?.trim()).toBe('Copied!')
  })

  it('copies an explicit shareUrl and uses a custom label', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    stubClipboard(writeText)
    const { button } = render(CopyButton, {
      id: 'b1',
      label: 'Copy battery link',
      shareUrl: 'http://example.test/take-battery/b1',
    })

    button('Copy battery link')!.click()
    await flush()

    expect(writeText).toHaveBeenCalledWith('http://example.test/take-battery/b1')
  })

  it('goes back to the label after 2 seconds', async () => {
    vi.useFakeTimers()
    stubClipboard(vi.fn().mockResolvedValue(undefined))
    const { button, el } = render(CopyButton, { id: 'tok-1' })

    button('Copy link')!.click()
    await vi.advanceTimersByTimeAsync(0)
    TestBed.tick()
    expect(el.textContent?.trim()).toBe('Copied!')

    await vi.advanceTimersByTimeAsync(2000)
    TestBed.tick()
    expect(el.textContent?.trim()).toBe('Copy link')
  })

  // The Clipboard API is missing on plain-http LAN origins.
  it('falls back to execCommand without a Clipboard API, and when it rejects', async () => {
    const execCommand = vi.fn().mockReturnValue(true)
    Object.defineProperty(document, 'execCommand', { value: execCommand, configurable: true })

    Object.defineProperty(navigator, 'clipboard', { value: undefined, configurable: true })
    const first = render(CopyButton, { id: 'a' })
    first.button('Copy link')!.click()
    await flush()
    expect(execCommand).toHaveBeenCalledWith('copy')
    expect(first.el.textContent?.trim()).toBe('Copied!')

    stubClipboard(vi.fn().mockRejectedValue(new Error('denied')))
    const second = render(CopyButton, { id: 'b' })
    second.button('Copy link')!.click()
    await flush()
    expect(execCommand).toHaveBeenCalledTimes(2)
    expect(second.el.textContent?.trim()).toBe('Copied!')
    // The temporary textarea is removed again.
    expect(document.querySelector('textarea')).toBeNull()
  })
})

describe('ConfirmDialog', () => {
  it('shows the title as the dialog label and emits confirmed and cancelled', () => {
    const { fixture, el, button } = render(ConfirmDialog, { title: 'Delete "Mood"?' })
    const confirmed = vi.fn()
    const cancelled = vi.fn()
    fixture.componentInstance.confirmed.subscribe(confirmed)
    fixture.componentInstance.cancelled.subscribe(cancelled)

    expect(el.querySelector('[role="dialog"]')?.getAttribute('aria-label')).toBe('Delete "Mood"?')
    button('Delete')!.click()
    button('Cancel')!.click()

    expect(confirmed).toHaveBeenCalledTimes(1)
    expect(cancelled).toHaveBeenCalledTimes(1)
  })

  it('takes its own message and button labels', () => {
    const { el, button } = render(ConfirmDialog, {
      title: 'Publish?',
      message: 'Anyone can see it.',
      confirmLabel: 'Publish',
    })
    expect(el.textContent).toContain('Anyone can see it.')
    expect(el.textContent).not.toContain('cannot be undone')
    expect(button('Publish')).toBeDefined()
  })

  it('disables Delete and shows progress while pending', () => {
    const { el, button } = render(ConfirmDialog, { title: 'Delete?', pending: true })

    const del = [...el.querySelectorAll('button')].find((b) => b.textContent?.includes('Deleting'))!
    expect(del.disabled).toBe(true)
    expect(button('Delete')).toBeUndefined()
    expect(button('Cancel')!.disabled).toBe(false)
  })
})
