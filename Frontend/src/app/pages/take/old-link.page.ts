import { Component, input } from '@angular/core'
import { NotFoundHint } from '@/ui/not-found-hint'

/** An old share link that leads nowhere. The others redirect (lib/old-share-link.ts). */
@Component({
  imports: [NotFoundHint],
  template: `
    <div class="flex min-h-[50vh] flex-col items-center justify-center gap-4">
      <p class="font-medium text-red-600">
        {{ kind() === 'form' ? 'Form' : 'Battery' }} not found.
      </p>
      <app-not-found-hint [kind]="kind()" />
    </div>
  `,
})
export class OldLinkPage {
  /** From the route data. */
  readonly kind = input.required<'form' | 'battery'>()
}
