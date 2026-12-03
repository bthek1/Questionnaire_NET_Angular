import { Component, inject, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { BatteriesService } from '@/api/batteries.service'
import { localDate } from '@/lib/format'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { Skeleton } from '@/ui/skeleton'

@Component({
  imports: [RouterLink, ButtonDirective, ConfirmDialog, CopyButton, Skeleton],
  template: `
    @if (batteries.isLoading() && !batteries.hasValue()) {
      <app-skeleton />
    } @else {
      @let list = batteries.hasValue() ? batteries.value() : [];
      <div class="space-y-6">
        <div class="flex items-center justify-between">
          <h1 class="text-2xl font-semibold">Battery Instances</h1>
          <a appButton routerLink="/batteries/new">+ Deploy Battery</a>
        </div>

        @if (list.length === 0) {
          <div
            class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
          >
            <p class="mb-4">No batteries deployed yet.</p>
            <a appButton variant="outline" routerLink="/batteries/new">Deploy one</a>
          </div>
        } @else {
          <div class="overflow-hidden rounded-lg border">
            <table class="w-full text-sm">
              <thead
                class="bg-[var(--color-muted)] text-left text-xs font-medium uppercase tracking-wide text-[var(--color-muted-foreground)]"
              >
                <tr>
                  <th class="px-4 py-3">Name</th>
                  <th class="px-4 py-3">Battery Type</th>
                  <th class="px-4 py-3">Status</th>
                  <th class="px-4 py-3">Created</th>
                  <th class="px-4 py-3 text-right">Actions</th>
                </tr>
              </thead>
              <tbody class="divide-y">
                @for (b of list; track b.id) {
                  <tr class="bg-[var(--color-card)] hover:bg-[var(--color-muted)]">
                    <td class="px-4 py-3 font-medium">{{ b.name || '—' }}</td>
                    <td class="px-4 py-3 text-[var(--color-muted-foreground)]">
                      {{ b.batteryTypeName }}
                    </td>
                    <td class="px-4 py-3">
                      <span
                        class="rounded px-2 py-0.5 text-xs font-medium"
                        [class]="
                          b.isComplete
                            ? 'bg-green-100 text-green-700'
                            : 'bg-yellow-100 text-yellow-700'
                        "
                        >{{ b.isComplete ? 'Complete' : 'Pending' }}</span
                      >
                    </td>
                    <td class="px-4 py-3 text-[var(--color-muted-foreground)]">
                      {{ localDate(b.createdAt) }}
                    </td>
                    <td class="px-4 py-3">
                      <div class="flex items-center justify-end gap-2">
                        <a
                          appButton
                          size="sm"
                          variant="outline"
                          [routerLink]="['/batteries', b.id]"
                          >View</a
                        >
                        <app-copy-button
                          [id]="b.shareToken"
                          label="Copy Link"
                          [shareUrl]="origin + '/take-battery/' + b.shareToken"
                        />
                        <button
                          appButton
                          size="sm"
                          variant="destructive"
                          type="button"
                          (click)="pendingDelete.set(b.id)"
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
            title="Delete Battery?"
            [pending]="remove.pending()"
            (cancelled)="pendingDelete.set(null)"
            (confirmed)="confirmDelete(id)"
          />
        }
      </div>
    }
  `,
})
export class BatteriesListPage {
  private api = inject(BatteriesService)
  protected readonly batteries = rxResource({ stream: () => this.api.list() })
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly localDate = localDate
  protected readonly origin = window.location.origin

  protected async confirmDelete(id: string) {
    await this.remove.run(id)
    this.pendingDelete.set(null)
    this.batteries.reload()
  }
}
