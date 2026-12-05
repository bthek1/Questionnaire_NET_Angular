import { Component, DOCUMENT, DestroyRef, computed, inject, input, signal } from '@angular/core'
import { ShareLinks } from '@/lib/share-links'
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
  private readonly document = inject(DOCUMENT)
  private readonly links = inject(ShareLinks)
  private readonly url = computed(() => this.shareUrl() ?? this.links.form(this.id()))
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
        .writeText(this.url())
        .then(done)
        .catch(() => this.fallback(done))
    } else {
      this.fallback(done)
    }
  }

  // Clipboard API is missing on plain-http LAN origins; execCommand still works there.
  private fallback(done: () => void) {
    const ta = this.document.createElement('textarea')
    ta.value = this.url()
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
