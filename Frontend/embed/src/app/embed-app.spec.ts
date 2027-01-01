import { Component, input } from '@angular/core'
import { TestBed } from '@angular/core/testing'
import type { ShareLink } from '@/api/public.service'
import { EmbedApp } from './embed-app'
import { NativeChannel, type FromNative } from './native'
import { TakeForm } from './take-form'

let made = 0

@Component({
  selector: 'app-take-form',
  template: `{{ link().token }} {{ slot() }} {{ canSignIn() }} #{{ n }} {{ state() }}`,
})
class StubTakeForm {
  readonly link = input.required<ShareLink>()
  readonly slot = input(false)
  readonly canSignIn = input(false)
  readonly state = input<string | null>(null)
  protected readonly n = ++made
}

describe('EmbedApp', () => {
  function setup() {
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
    const receive = (message: FromNative) => {
      open(message)
      fixture.detectChanges()
      return (fixture.nativeElement as HTMLElement).textContent?.trim()
    }
    const show = (token: string, signedIn = true) =>
      receive({ type: 'open', link: { tenant: 'org', token }, slot: true, signedIn })
    return { channel, receive, show }
  }

  it('shows each form .NET opens in a fresh component, and one opened twice only once', () => {
    const { channel, show } = setup()
    expect(channel.send).toHaveBeenCalledWith({ type: 'hello' })
    expect(show('a')).toBe('a true false #1')
    expect(show('a')).toBe('a true false #1')
    expect(show('b')).toBe('b true false #2')
  })

  it('says what came of a completed form, and opens it again unless it was sent', () => {
    const { receive } = setup()
    const link = { tenant: 'org', token: 'a' }
    expect(receive({ type: 'open', link, slot: false, signedIn: true, state: 'saved' })).toBe(
      'a false false #1 saved',
    )
    expect(receive({ type: 'submit', state: 'sent' })).toBe('a false false #1 sent')
    expect(receive({ type: 'submit', state: 'review' })).toBe('a false false #2 review')
    expect(receive({ type: 'submit', state: null })).toBe('a false false #3')
  })

  it('offers a visitor to sign in, and loads the form again after it', () => {
    const { receive, show } = setup()
    expect(show('a', false)).toBe('a true true #1')
    expect(receive({ type: 'signed-in' })).toBe('a true false #2')
  })
})
