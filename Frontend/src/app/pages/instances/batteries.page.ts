import { Component, inject, signal } from '@angular/core'
import { RouterLink } from '@angular/router'
import { BatteriesService } from '@/api/batteries.service'
import { BATTERY_STATUS_LABEL, batteryStatus } from '@/lib/form-status'
import { CreatedInstances } from '@/lib/created-instances'
import { localDate } from '@/lib/format'
import { BATTERY_SORTS, pagedList } from '@/lib/paged-list'
import type { Battery } from '@/types'
import { ButtonDirective } from '@/ui/button'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'
import { RenameInstance } from './rename-instance'

/** Like FormInstancesPage, for batteries. */
@Component({
  imports: [RouterLink, ButtonDirective, LIST_CONTROLS, Skeleton, StatusBadge, RenameInstance],
  template: `
    <div class="space-y-6">
      <div class="flex items-start justify-between gap-4">
        <div class="space-y-1">
          <h1 class="text-2xl font-semibold">Battery Instances</h1>
          <p class="text-sm text-[var(--color-muted-foreground)]">
            Every battery and its status. You can rename and open the batteries you created in this
            browser until they are complete.
          </p>
        </div>
        <a appButton class="shrink-0" routerLink="/instances/batteries/new">+ New Battery</a>
      </div>

      <app-list-controls
        [list]="batteries"
        searchLabel="Search by name or type"
        [statuses]="statusLabel"
      />

      @let page = batteries.data();
      @if (batteries.error()) {
        <app-list-error [list]="batteries" what="batteries" />
      } @else if (!page) {
        <app-skeleton />
      } @else if (page.items.length === 0 && batteries.filtered()) {
        <app-no-matches [list]="batteries" />
      } @else if (page.items.length === 0) {
        <p
          class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
        >
          No batteries yet.
        </p>
      } @else {
        <div class="overflow-x-auto rounded-lg border" [attr.aria-busy]="batteries.loading()">
          <table class="w-full text-sm">
            <thead
              class="bg-[var(--color-muted)] text-left text-xs font-medium uppercase tracking-wide text-[var(--color-muted-foreground)]"
            >
              <tr>
                <th class="px-4 py-3">Name</th>
                <th class="px-4 py-3">Battery Type</th>
                <th class="px-4 py-3">Status</th>
                <th class="px-4 py-3">Submitted</th>
                <th class="px-4 py-3">Created</th>
              </tr>
            </thead>
            <tbody class="divide-y">
              @for (b of page.items; track b.id) {
                <tr class="bg-[var(--color-card)]">
                  <td class="px-4 py-3 font-medium">
                    {{ b.name || '—' }}
                    @if (token(b); as token) {
                      <div class="mt-2 flex gap-2">
                        <button
                          appButton
                          size="sm"
                          variant="outline"
                          type="button"
                          (click)="renaming.set({ name: b.name, token })"
                        >
                          Rename
                        </button>
                        <a appButton size="sm" [routerLink]="['/take-battery', token]">Open</a>
                      </div>
                    }
                  </td>
                  <td class="px-4 py-3 text-[var(--color-muted-foreground)]">
                    {{ b.batteryTypeName }}
                  </td>
                  <td class="px-4 py-3">
                    <app-status-badge [status]="batteryStatus(b)">{{
                      statusLabel[batteryStatus(b)]
                    }}</app-status-badge>
                  </td>
                  <td class="whitespace-nowrap px-4 py-3 text-[var(--color-muted-foreground)]">
                    {{ submitted(b) }} of {{ b.forms.length }}
                  </td>
                  <td class="whitespace-nowrap px-4 py-3 text-[var(--color-muted-foreground)]">
                    {{ localDate(b.createdAt) }}
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-pager [list]="batteries" />
      }

      @if (renaming(); as r) {
        <app-rename-instance
          kind="battery"
          [name]="r.name"
          [shareToken]="r.token"
          (renamed)="renaming.set(null); batteries.reload()"
          (cancelled)="renaming.set(null)"
        />
      }
    </div>
  `,
})
export class BatteryInstancesPage {
  private api = inject(BatteriesService)
  protected readonly batteries = pagedList((query) => this.api.list(query), BATTERY_SORTS)
  protected readonly batteryStatus = batteryStatus
  protected readonly statusLabel = BATTERY_STATUS_LABEL
  protected readonly localDate = localDate
  private created = inject(CreatedInstances)
  protected readonly renaming = signal<{ name: string; token: string } | null>(null)

  /** The key to a battery this browser created, while it can still change. */
  protected token(battery: Battery) {
    return battery.isComplete ? undefined : this.created.token(battery.id)
  }

  protected submitted(battery: Battery) {
    return battery.forms.filter((f) => f.submittedAt).length
  }
}
