import { Component, inject, signal } from '@angular/core'
import { RouterLink } from '@angular/router'
import { FormsService } from '@/api/forms.service'
import { FORM_STATUS_LABEL, formStatus } from '@/lib/form-status'
import { CreatedInstances } from '@/lib/created-instances'
import { localDate } from '@/lib/format'
import { FORM_SORTS, pagedList } from '@/lib/paged-list'
import type { Form } from '@/types'
import { ButtonDirective } from '@/ui/button'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'
import { RenameInstance } from './rename-instance'

/**
 * Every form of every owner with its status, for visitors without an account. They can
 * rename and fill in the ones created in this browser; nothing here deletes.
 */
@Component({
  imports: [RouterLink, ButtonDirective, LIST_CONTROLS, Skeleton, StatusBadge, RenameInstance],
  template: `
    <div class="space-y-6">
      <div class="flex items-start justify-between gap-4">
        <div class="space-y-1">
          <h1 class="text-2xl font-semibold">Forms</h1>
          <p class="text-sm text-[var(--color-muted-foreground)]">
            Every form and its status. Create a form or pick an underlined one to fill in. You can
            rename and open the forms you created in this browser until you submit them.
          </p>
        </div>
        <a appButton class="shrink-0" routerLink="/instances/forms/new">+ New Form</a>
      </div>

      <app-list-controls [list]="forms" searchLabel="Search by name or type" />

      @let page = forms.data();
      @if (forms.error()) {
        <app-list-error [list]="forms" what="forms" />
      } @else if (!page) {
        <app-skeleton />
      } @else if (page.items.length === 0 && forms.filtered()) {
        <app-no-matches [list]="forms" />
      } @else if (page.items.length === 0) {
        <p
          class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
        >
          No forms yet.
        </p>
      } @else {
        <div class="overflow-x-auto rounded-lg border" [attr.aria-busy]="forms.loading()">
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
              @for (form of page.items; track form.id) {
                <tr class="bg-[var(--color-card)]">
                  <td class="px-4 py-3 font-medium">
                    @if (form.isPublic) {
                      <a
                        [routerLink]="['/browse', form.id]"
                        class="text-[var(--color-primary)] underline underline-offset-2 hover:decoration-2"
                        >{{ form.formType.title }}</a
                      >
                    } @else {
                      {{ form.formType.title }}
                    }
                    @if (token(form); as token) {
                      <div class="mt-2 flex gap-2">
                        <button
                          appButton
                          size="sm"
                          variant="outline"
                          type="button"
                          (click)="renaming.set({ name: form.name, token })"
                        >
                          Rename
                        </button>
                        <a appButton size="sm" [routerLink]="['/take', token]">Open</a>
                      </div>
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
        <app-pager [list]="forms" />
      }

      @if (renaming(); as r) {
        <app-rename-instance
          kind="form"
          [name]="r.name"
          [shareToken]="r.token"
          (renamed)="renaming.set(null); forms.reload()"
          (cancelled)="renaming.set(null)"
        />
      }
    </div>
  `,
})
export class FormInstancesPage {
  private api = inject(FormsService)
  protected readonly forms = pagedList((query) => this.api.list(query), FORM_SORTS)
  protected readonly formStatus = formStatus
  protected readonly statusLabel = FORM_STATUS_LABEL
  protected readonly localDate = localDate
  private created = inject(CreatedInstances)
  protected readonly renaming = signal<{ name: string; token: string } | null>(null)

  /** The key to a form this browser created, while it can still change. */
  protected token(form: Form) {
    return form.submittedAt ? undefined : this.created.token(form.id)
  }
}
