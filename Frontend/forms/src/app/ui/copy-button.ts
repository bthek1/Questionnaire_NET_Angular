import { Component, DOCUMENT, DestroyRef, inject, input, signal } from '@angular/core'
import { ButtonDirective } from '@shared/ui/button'

@Component({
  selector: 'app-copy-button',
  imports: [ButtonDirective],
  template: `<button appButton size="sm" variant="outline" type="button" (click)="copy()">
    {{ copied() ? 'Copied!' : label() }}
  </button>`,
})
export class CopyButton {
  readonly label = input('Copy link')
  readonly shareUrl = input.required<string>()
  protected readonly copied = signal(false)
  private readonly document = inject(DOCUMENT)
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
      navigator.clipboard
        .writeText(this.shareUrl())
        .then(done)
        .catch(() => this.fallback(done))
    } else {
      this.fallback(done)
    }
  }

  // Clipboard API is missing on plain-http LAN origins; execCommand still works there.
  private fallback(done: () => void) {
    const ta = this.document.createElement('textarea')
    ta.value = this.shareUrl()
    ta.style.cssText = 'position:fixed;top:-9999px;left:-9999px;opacity:0'
    this.document.body.appendChild(ta)
    ta.focus()
    ta.select()
    try {
      this.document.execCommand('copy')
      done()
    } finally {
      this.document.body.removeChild(ta)
    }
  }
}
