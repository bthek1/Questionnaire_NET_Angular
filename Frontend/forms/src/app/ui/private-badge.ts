import { Component } from '@angular/core'

/** Marks a form type, form or battery that only the own organisation can open. */
@Component({
  selector: 'app-private-badge',
  template: `<span
    title="Only your organisation can open this"
    class="inline-flex items-center whitespace-nowrap rounded-full bg-[var(--color-muted)] px-2.5 py-0.5 text-xs font-medium text-[var(--color-foreground)]"
    >Private</span
  >`,
})
export class PrivateBadge {}
