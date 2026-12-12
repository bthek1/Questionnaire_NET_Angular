import { Component, inject } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { PublicFormsService } from '@/api/public-forms.service'
import { localDate } from '@/lib/format'
import { ButtonDirective } from '@/ui/button'
import { Skeleton } from '@/ui/skeleton'

/** The public forms of every owner. Open to visitors without an account. */
@Component({
  imports: [RouterLink, ButtonDirective, Skeleton],
  template: `
    <div class="space-y-6">
      <div class="space-y-1">
        <h1 class="text-2xl font-semibold">Open Forms</h1>
        <p class="text-sm text-[var(--color-muted-foreground)]">
          Anyone can fill in these forms. You do not need an account.
        </p>
      </div>

      @if (forms.isLoading() && !forms.hasValue()) {
        <app-skeleton />
      } @else if (!forms.hasValue()) {
        <div class="rounded-lg border border-dashed p-12 text-center">
          <p role="alert" class="mb-4 text-red-600">Could not load the forms.</p>
          <button appButton variant="outline" type="button" (click)="forms.reload()">
            Try again
          </button>
        </div>
      } @else {
        <ul class="grid gap-4 sm:grid-cols-2">
          @for (form of forms.value(); track form.id) {
            <li>
              <a
                [routerLink]="['/browse', form.id]"
                data-testid="open-form"
                class="block h-full rounded-lg border border-[var(--color-border)] bg-[var(--color-card)] p-5 shadow-sm transition-colors hover:border-[var(--color-primary)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--color-primary)]"
              >
                <h2 class="break-words font-semibold">{{ form.title }}</h2>
                @if (form.name) {
                  <p class="mt-1 break-words text-sm">{{ form.name }}</p>
                }
                <p class="mt-3 text-xs text-[var(--color-muted-foreground)]">
                  Added {{ localDate(form.createdAt) }}
                </p>
              </a>
            </li>
          } @empty {
            <li
              class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)] sm:col-span-2"
            >
              There are no open forms right now.
            </li>
          }
        </ul>
      }
    </div>
  `,
})
export class BrowseListPage {
  private api = inject(PublicFormsService)
  protected readonly localDate = localDate
  protected readonly forms = rxResource({ stream: () => this.api.list() })
}
