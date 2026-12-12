import { Component, inject } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { PublicFormsService } from '@/api/public-forms.service'
import { FORM_STATUS_LABEL, formStatus } from '@/lib/form-status'
import { localDate } from '@/lib/format'
import { ButtonDirective } from '@/ui/button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'

/** Every form of every owner with its status, read-only. Open to visitors without an account. */
@Component({
  imports: [RouterLink, ButtonDirective, Skeleton, StatusBadge],
  template: `
    <div class="space-y-6">
      <div class="space-y-1">
        <h1 class="text-2xl font-semibold">Forms</h1>
        <p class="text-sm text-[var(--color-muted-foreground)]">
          Every form and its status. Anyone can fill in the underlined forms, without an account.
          Answers are visible only to the owner.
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
      } @else if (forms.value().length === 0) {
        <p
          class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
        >
          No forms deployed yet.
        </p>
      } @else {
        <div class="overflow-x-auto rounded-lg border">
          <table class="w-full text-sm">
            <thead
              class="bg-[var(--color-muted)] text-left text-xs font-medium uppercase tracking-wide text-[var(--color-muted-foreground)]"
            >
              <tr>
                <th class="px-4 py-3">Type</th>
                <th class="px-4 py-3">Name</th>
                <th class="px-4 py-3">Status</th>
                <th class="px-4 py-3">Created</th>
              </tr>
            </thead>
            <tbody class="divide-y">
              @for (form of forms.value(); track form.id) {
                <tr class="bg-[var(--color-card)]">
                  <td class="px-4 py-3 font-medium">
                    @if (form.isPublic) {
                      <a
                        [routerLink]="['/browse', form.id]"
                        class="text-[var(--color-primary)] underline underline-offset-2 hover:decoration-2"
                        >{{ form.formTypeTitle }}</a
                      >
                    } @else {
                      {{ form.formTypeTitle }}
                    }
                  </td>
                  <td class="px-4 py-3 text-[var(--color-muted-foreground)]">
                    {{ form.name || '—' }}
                  </td>
                  <td class="px-4 py-3">
                    <app-status-badge [status]="formStatus(form)">{{
                      statusLabel[formStatus(form)]
                    }}</app-status-badge>
                  </td>
                  <td class="whitespace-nowrap px-4 py-3 text-[var(--color-muted-foreground)]">
                    {{ localDate(form.createdAt) }}
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </div>
  `,
})
export class FormInstancesPage {
  private api = inject(PublicFormsService)
  protected readonly forms = rxResource({ stream: () => this.api.formInstances() })
  protected readonly formStatus = formStatus
  protected readonly statusLabel = FORM_STATUS_LABEL
  protected readonly localDate = localDate
}
