import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core'
import { buildShareUrl } from '@/lib/utils'
import { ButtonDirective } from './button'

@Component({
  selector: 'app-copy-button',
  imports: [ButtonDirective],
  template: `<button appButton size="sm" variant="outline" type="button" (click)="copy()">
    {{ copied() ? 'Copied!' : label() }}
  </button>`,
})
export class CopyButton {
  readonly id = input.required<string>()
  readonly label = input('Copy link')
  readonly shareUrl = input<string | undefined>(undefined)
  protected readonly copied = signal(false)
  private readonly url = computed(() => this.shareUrl() ?? buildShareUrl(this.id()))
  private timer: ReturnType<typeof setTimeout> | undefined

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.timer))
  }

  protected copy() {
    const done = () => {
      this.copied.set(true)
      clearTimeout(this.timer)
      this.timer = setTimeout(() => this.copied.set(false), 2000)
    }
    if (navigator.clipboard) {
      navigator.clipboard.writeText(this.url()).then(done).catch(() => this.fallback(done))
    } else {
      this.fallback(done)
    }
  }

  // Clipboard API is missing on plain-http LAN origins; execCommand still works there.
  private fallback(done: () => void) {
    const ta = document.createElement('textarea')
    ta.value = this.url()
    ta.style.cssText = 'position:fixed;top:-9999px;left:-9999px;opacity:0'
    document.body.appendChild(ta)
    ta.focus()
    ta.select()
    try {
      document.execCommand('copy')
      done()
    } finally {
      document.body.removeChild(ta)
    }
  }
}
