import { Component, computed, inject, input } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { BatteriesService } from '@/api/batteries.service'
import { SlotSurvey } from './slot-survey'

@Component({
  imports: [SlotSurvey],
  template: `
    @if (battery.isLoading() && !battery.hasValue()) {
      <div class="flex min-h-[50vh] items-center justify-center">
        <span class="text-[var(--color-muted-foreground)]">Loading battery…</span>
      </div>
    } @else if (!battery.hasValue()) {
      <div class="flex min-h-[50vh] flex-col items-center justify-center gap-4">
        <p class="font-medium text-red-600">Battery not found.</p>
        <p class="text-sm text-[var(--color-muted-foreground)]">
          The link may be invalid or the battery has been removed.
        </p>
      </div>
    } @else if (current(); as slot) {
      <div class="space-y-4">
        <div
          class="flex items-center justify-between rounded-lg border bg-[var(--color-card)] px-4 py-3"
        >
          <span class="text-sm font-medium">Survey {{ completed() + 1 }} of {{ total() }}</span>
          <span class="text-sm text-[var(--color-muted-foreground)]">
            {{ slot.formTypeName }}
          </span>
        </div>
        <!-- A one-item loop tracked by token gives each slot a fresh component. -->
        @for (s of [slot]; track s.shareToken) {
          <app-slot-survey [slot]="s" (submitted)="battery.reload()" />
        }
      </div>
    } @else {
      <div class="flex min-h-[50vh] flex-col items-center justify-center gap-3 text-center">
        <h1 class="text-2xl font-semibold">All done!</h1>
        <p class="text-[var(--color-muted-foreground)]">
          Thank you — all surveys in this battery are complete.
        </p>
      </div>
    }
  `,
})
export class TakeBatteryPage {
  readonly shareToken = input.required<string>()
  private api = inject(BatteriesService)

  // Reloading after every slot, the last one included, moves the respondent to the next
  // slot or to "All done!". They never land on an owner page.
  protected readonly battery = rxResource({
    params: () => this.shareToken(),
    stream: ({ params }) => this.api.getByToken(params),
  })
  private readonly slots = computed(() =>
    this.battery.hasValue() ? this.battery.value().forms : [],
  )
  private readonly unsubmitted = computed(() =>
    this.slots()
      .filter((s) => !s.submittedAt)
      .sort((a, b) => (a.order ?? Infinity) - (b.order ?? Infinity) || 0),
  )
  protected readonly current = computed(() => this.unsubmitted()[0])
  protected readonly total = computed(() => this.slots().length)
  protected readonly completed = computed(() => this.total() - this.unsubmitted().length)
}
