import { Component, inject } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { PublicService } from '@/api/public.service'
import { ButtonDirective } from '@/ui/button'
import { Skeleton } from '@/ui/skeleton'

/** Where a visitor without a link starts: every organisation with a public form, by id. */
@Component({
  imports: [RouterLink, ButtonDirective, Skeleton],
  template: `
    <div class="space-y-6">
      <div class="space-y-1">
        <h1 class="text-2xl font-semibold">Organisations</h1>
        <p class="text-sm text-[var(--color-muted-foreground)]">
          Choose an organisation to see its public forms and batteries. You do not need an account.
        </p>
      </div>
      @if (organisations.error()) {
        <div class="rounded-lg border border-dashed p-12 text-center">
          <p role="alert" class="mb-4 text-red-600">Could not load the organisations.</p>
          <button appButton variant="outline" type="button" (click)="organisations.reload()">
            Try again
          </button>
        </div>
      } @else if (!organisations.hasValue()) {
        <app-skeleton />
      } @else {
        <ul class="space-y-3">
          @for (org of organisations.value(); track org.id) {
            <li
              class="flex flex-col gap-3 rounded-lg border border-[var(--color-border)] bg-[var(--color-card)] p-4 shadow-sm sm:flex-row sm:items-center sm:justify-between"
            >
              <span class="font-mono text-sm break-all">{{ org.id }}</span>
              <span class="flex shrink-0 gap-2">
                <a appButton variant="outline" size="sm" [routerLink]="['/o', org.id, 'forms']"
                  >Forms ({{ org.forms }})</a
                >
                <a appButton variant="outline" size="sm" [routerLink]="['/o', org.id, 'batteries']"
                  >Batteries ({{ org.batteries }})</a
                >
              </span>
            </li>
          } @empty {
            <li
              class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
            >
              No organisation has public forms yet.
            </li>
          }
        </ul>
      }
    </div>
  `,
})
export class OrganisationsPage {
  private api = inject(PublicService)
  protected readonly organisations = rxResource({ stream: () => this.api.tenants() })
}
