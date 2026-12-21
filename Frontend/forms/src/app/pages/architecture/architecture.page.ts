import { Component, signal } from '@angular/core'
// Imported, not copied to public/, so the page always shows the diagram in Docs/.
import diagram from '../../../../../../Docs/architecture.svg' with { loader: 'file' }
import { ButtonDirective } from '@shared/ui/button'

/** The architecture diagram of this app, from Docs/architecture.svg. */
@Component({
  imports: [ButtonDirective],
  template: `
    <div class="space-y-6">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 class="text-2xl font-semibold">Architecture</h1>
          <p class="text-sm text-[var(--color-muted-foreground)]">
            The frontend, the API, the database and the messages between them.
          </p>
        </div>
        <div class="flex gap-2">
          <button
            appButton
            variant="outline"
            size="sm"
            type="button"
            [attr.aria-pressed]="fullSize()"
            (click)="fullSize.set(!fullSize())"
          >
            Full size
          </button>
          <a appButton variant="outline" size="sm" [href]="diagram" target="_blank" rel="noopener"
            >Open in new tab</a
          >
        </div>
      </div>

      @if (failed()) {
        <p
          role="alert"
          class="rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700"
        >
          The diagram could not be loaded.
        </p>
      } @else {
        <!-- Focusable, so the keyboard can scroll it. -->
        <div
          role="region"
          aria-label="Architecture diagram"
          tabindex="0"
          class="overflow-auto rounded-lg border border-[var(--color-border)]"
          [class.max-h-[80vh]]="fullSize()"
        >
          <img
            [src]="diagram"
            alt="Angular frontend, ASP.NET Core API, PostgreSQL tables, RabbitMQ and the form event log flow"
            class="block"
            [class]="fullSize() ? 'max-w-none' : 'w-full'"
            (error)="failed.set(true)"
          />
        </div>
      }
    </div>
  `,
})
export class ArchitecturePage {
  protected readonly diagram = diagram
  protected readonly fullSize = signal(false)
  protected readonly failed = signal(false)
}
