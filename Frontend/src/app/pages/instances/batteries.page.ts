import { Component, inject } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { PublicFormsService } from '@/api/public-forms.service'
import { FORM_STATUS_LABEL, batteryStatus } from '@/lib/form-status'
import { localDate } from '@/lib/format'
import type { PublicBatteryInstance } from '@/types'
import { ButtonDirective } from '@/ui/button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'

/** Every battery of every owner with its status, read-only. Open to visitors without an account. */
@Component({
  imports: [ButtonDirective, Skeleton, StatusBadge],
  template: `
    <div class="space-y-6">
      <div class="space-y-1">
        <h1 class="text-2xl font-semibold">Battery Instances</h1>
        <p class="text-sm text-[var(--color-muted-foreground)]">
          Every battery and its status. Answers are visible only to the owner.
        </p>
      </div>

      @if (batteries.isLoading() && !batteries.hasValue()) {
        <app-skeleton />
      } @else if (!batteries.hasValue()) {
        <div class="rounded-lg border border-dashed p-12 text-center">
          <p role="alert" class="mb-4 text-red-600">Could not load the batteries.</p>
          <button appButton variant="outline" type="button" (click)="batteries.reload()">
            Try again
          </button>
        </div>
      } @else if (batteries.value().length === 0) {
        <p
          class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
        >
          No batteries deployed yet.
        </p>
      } @else {
        <div class="overflow-x-auto rounded-lg border">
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
              @for (b of batteries.value(); track b.id) {
                <tr class="bg-[var(--color-card)]">
                  <td class="px-4 py-3 font-medium">{{ b.name || '—' }}</td>
                  <td class="px-4 py-3 text-[var(--color-muted-foreground)]">
                    {{ b.batteryTypeTitle }}
                  </td>
                  <td class="px-4 py-3">
                    <app-status-badge [status]="batteryStatus(b)">{{
                      b.isComplete ? 'Complete' : statusLabel[batteryStatus(b)]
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
      }
    </div>
  `,
})
export class BatteryInstancesPage {
  private api = inject(PublicFormsService)
  protected readonly batteries = rxResource({ stream: () => this.api.batteryInstances() })
  protected readonly batteryStatus = batteryStatus
  protected readonly statusLabel = FORM_STATUS_LABEL
  protected readonly localDate = localDate

  protected submitted(battery: PublicBatteryInstance) {
    return battery.forms.filter((f) => f.submittedAt).length
  }
}
