import { Component, inject, input } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { BatteriesService } from '@/api/batteries.service'
import { localDateTime } from '@/lib/format'
import { ButtonDirective } from '@/ui/button'
import { CopyButton } from '@/ui/copy-button'

const DONE = 'bg-green-100 text-green-700'
const PENDING = 'bg-yellow-100 text-yellow-700'

@Component({
  imports: [RouterLink, ButtonDirective, CopyButton],
  template: `
    @if (battery.isLoading() && !battery.hasValue()) {
      <div class="h-32 animate-pulse rounded-lg bg-[var(--color-muted)]"></div>
    } @else if (!battery.hasValue()) {
      <p class="text-[var(--color-muted-foreground)]">Battery not found.</p>
    } @else {
      @let b = battery.value();
      @let shareUrl = origin + '/take-battery/' + b.shareToken;
      <div class="space-y-6">
        <div class="flex items-center justify-between">
          <div>
            <h1 class="text-2xl font-semibold">{{ b.name || b.batteryTypeName }}</h1>
            <p class="text-sm text-[var(--color-muted-foreground)]">Type: {{ b.batteryTypeName }}</p>
          </div>
          <span class="rounded px-3 py-1 text-sm font-medium" [class]="b.isComplete ? done : pending">
            {{ b.isComplete ? 'Complete' : 'Pending' }}
          </span>
        </div>

        <div class="flex items-center gap-2 rounded-lg border p-4">
          <span class="flex-1 truncate font-mono text-sm text-[var(--color-muted-foreground)]">
            {{ shareUrl }}
          </span>
          <app-copy-button [id]="b.shareToken" label="Copy Link" [shareUrl]="shareUrl" />
        </div>

        <div class="overflow-hidden rounded-lg border">
          <table class="w-full text-sm">
            <thead
              class="bg-[var(--color-muted)] text-left text-xs font-medium uppercase tracking-wide text-[var(--color-muted-foreground)]"
            >
              <tr>
                <th class="px-4 py-3">#</th>
                <th class="px-4 py-3">Survey</th>
                <th class="px-4 py-3">Status</th>
                <th class="px-4 py-3">Submitted</th>
                <th class="px-4 py-3 text-right">Results</th>
              </tr>
            </thead>
            <tbody class="divide-y">
              @for (slot of b.questionnaires; track slot.questionnaireId) {
                <tr class="bg-[var(--color-card)]">
                  <td class="px-4 py-3 text-[var(--color-muted-foreground)]">{{ slot.order + 1 }}</td>
                  <td class="px-4 py-3 font-medium">{{ slot.questionnaireTypeName }}</td>
                  <td class="px-4 py-3">
                    <span
                      class="rounded px-2 py-0.5 text-xs font-medium"
                      [class]="slot.submittedAt ? done : pending"
                      >{{ slot.submittedAt ? 'Submitted' : 'Pending' }}</span
                    >
                  </td>
                  <td class="px-4 py-3 text-[var(--color-muted-foreground)]">
                    {{ slot.submittedAt ? localDateTime(slot.submittedAt) : '—' }}
                  </td>
                  <td class="px-4 py-3 text-right">
                    @if (slot.submittedAt) {
                      <a
                        appButton
                        size="sm"
                        variant="outline"
                        [routerLink]="['/questionnaires', slot.questionnaireId, 'results']"
                        >Results</a
                      >
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }
  `,
})
export class BatteryDetailPage {
  readonly id = input.required<string>()
  private api = inject(BatteriesService)
  protected readonly battery = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  })
  protected readonly origin = window.location.origin
  protected readonly localDateTime = localDateTime
  protected readonly done = DONE
  protected readonly pending = PENDING
}
