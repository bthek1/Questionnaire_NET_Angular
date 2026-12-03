import { Component, inject, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { BatteryTypesService } from '@/api/battery-types.service'
import { localDate } from '@/lib/format'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { Skeleton } from '@/ui/skeleton'

@Component({
  imports: [RouterLink, ButtonDirective, ConfirmDialog, Skeleton],
  template: `
    @if (types.isLoading() && !types.hasValue()) {
      <app-skeleton />
    } @else {
      @let list = types.hasValue() ? types.value() : [];
      <div class="space-y-6">
        <div class="flex items-center justify-between">
          <h1 class="text-2xl font-semibold">Battery Types</h1>
          <a appButton routerLink="/battery-types/new">+ New Battery Type</a>
        </div>

        @if (list.length === 0) {
          <div
            class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
          >
            <p class="mb-4">No battery types yet.</p>
            <a appButton variant="outline" routerLink="/battery-types/new">Create one</a>
          </div>
        } @else {
          <div class="overflow-hidden rounded-lg border">
            <table class="w-full text-sm">
              <thead
                class="bg-[var(--color-muted)] text-left text-xs font-medium uppercase tracking-wide text-[var(--color-muted-foreground)]"
              >
                <tr>
                  <th class="px-4 py-3">Title</th>
                  <th class="px-4 py-3">Surveys</th>
                  <th class="px-4 py-3">Created</th>
                  <th class="px-4 py-3 text-right">Actions</th>
                </tr>
              </thead>
              <tbody class="divide-y">
                @for (bt of list; track bt.id) {
                  <tr class="bg-[var(--color-card)] hover:bg-[var(--color-muted)]">
                    <td class="px-4 py-3 font-medium">{{ bt.title }}</td>
                    <td class="px-4 py-3 text-[var(--color-muted-foreground)]">
                      {{ bt.questionnaireTypeIds.length }}
                    </td>
                    <td class="px-4 py-3 text-[var(--color-muted-foreground)]">
                      {{ localDate(bt.createdAt) }}
                    </td>
                    <td class="px-4 py-3">
                      <div class="flex items-center justify-end gap-2">
                        <a
                          appButton
                          size="sm"
                          variant="outline"
                          [routerLink]="['/battery-types', bt.id]"
                          >Edit</a
                        >
                        <a
                          appButton
                          size="sm"
                          variant="outline"
                          routerLink="/batteries/new"
                          [queryParams]="{ batteryTypeId: bt.id }"
                          >Deploy</a
                        >
                        <button
                          appButton
                          size="sm"
                          variant="destructive"
                          type="button"
                          (click)="pendingDelete.set(bt.id)"
                        >
                          Delete
                        </button>
                      </div>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }

        @if (pendingDelete(); as id) {
          <app-confirm-dialog
            title="Delete Battery Type?"
            [pending]="remove.pending()"
            (cancelled)="pendingDelete.set(null)"
            (confirmed)="confirmDelete(id)"
          />
        }
      </div>
    }
  `,
})
export class BatteryTypesListPage {
  private api = inject(BatteryTypesService)
  protected readonly types = rxResource({ stream: () => this.api.list() })
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly localDate = localDate

  protected async confirmDelete(id: string) {
    await this.remove.run(id)
    this.pendingDelete.set(null)
    this.types.reload()
  }
}
