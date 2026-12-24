import { Component, input } from '@angular/core'
import { TestBed } from '@angular/core/testing'
import type { ShareLink } from '@/api/public.service'
import { EmbedApp } from './embed-app'
import { NativeChannel, type FromNative } from './native'
import { TakeForm } from './take-form'

let made = 0

@Component({ selector: 'app-take-form', template: `{{ link().token }} {{ slot() }} #{{ n }}` })
class StubTakeForm {
  readonly link = input.required<ShareLink>()
  readonly slot = input(false)
  protected readonly n = ++made
}

describe('EmbedApp', () => {
  it('shows each form .NET opens in a fresh component, and one opened twice only once', () => {
    made = 0
    let open!: (message: FromNative) => void
    const channel = {
      native: true,
      send: vi.fn(),
      on: (listener: (message: FromNative) => void) => {
        open = listener
        return () => undefined
      },
    }
    TestBed.configureTestingModule({ providers: [{ provide: NativeChannel, useValue: channel }] })
    TestBed.overrideComponent(EmbedApp, {
      remove: { imports: [TakeForm] },
      add: { imports: [StubTakeForm] },
    })
    const fixture = TestBed.createComponent(EmbedApp)
    const show = (token: string) => {
      open({ type: 'open', link: { tenant: 'org', token }, slot: true })
      fixture.detectChanges()
      return (fixture.nativeElement as HTMLElement).textContent?.trim()
    }

    expect(channel.send).toHaveBeenCalledWith({ type: 'hello' })
    expect(show('a')).toBe('a true #1')
    expect(show('a')).toBe('a true #1')
    expect(show('b')).toBe('b true #2')
  })
})
