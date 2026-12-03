import { Component, inject, input, linkedSignal, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { Router } from '@angular/router'
import { BatteriesService } from '@/api/batteries.service'
import { BatteryTypesService } from '@/api/battery-types.service'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'

@Component({
  imports: [ButtonDirective, FORM_FIELDS],
  template: `
    <div class="mx-auto max-w-md space-y-6">
      <h1 class="text-2xl font-semibold">Deploy Battery</h1>
      <form class="space-y-4" (submit)="submit($event)">
        <div class="space-y-1.5">
          <label appLabel for="battery-type">Battery Type</label>
          @if (types.isLoading() && !types.hasValue()) {
            <div class="h-9 animate-pulse rounded-md bg-[var(--color-muted)]"></div>
          } @else {
            <select
              id="battery-type"
              class="w-full rounded-md border border-[var(--color-border)] bg-[var(--color-card)] px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-[var(--color-primary)]"
              (change)="selectedTypeId.set($any($event.target).value)"
            >
              <option value="">Select a battery type…</option>
              @for (bt of types.hasValue() ? types.value() : []; track bt.id) {
                <option [value]="bt.id" [selected]="bt.id === selectedTypeId()">
                  {{ bt.title }}
                </option>
              }
            </select>
          }
        </div>
        <div class="space-y-1.5">
          <label appLabel for="name">Name (optional)</label>
          <input
            appInput
            id="name"
            placeholder="e.g. Cohort A – May 2026"
            [value]="name()"
            (input)="name.set($any($event.target).value)"
          />
        </div>
        @if (error()) {
          <p class="text-xs text-red-500">{{ error() }}</p>
        }
        @if (create.error()) {
          <p class="text-xs text-red-500">Failed to deploy. Please try again.</p>
        }
        <div class="flex gap-2">
          <button appButton type="submit" [disabled]="!selectedTypeId() || create.pending()">
            {{ create.pending() ? 'Deploying…' : 'Deploy' }}
          </button>
          <button appButton type="button" variant="outline" (click)="cancel()">Cancel</button>
        </div>
      </form>
    </div>
  `,
})
export class NewBatteryPage {
  /** Optional ?batteryTypeId= preselection. */
  readonly batteryTypeId = input<string | undefined>(undefined)
  private api = inject(BatteriesService)
  private typesApi = inject(BatteryTypesService)
  private router = inject(Router)
  protected readonly types = rxResource({ stream: () => this.typesApi.list() })
  protected readonly selectedTypeId = linkedSignal(() => this.batteryTypeId() ?? '')
  protected readonly name = signal('')
  protected readonly error = signal<string | null>(null)
  protected readonly create = mutation(this.api.create.bind(this.api))

  protected async submit(event: Event) {
    event.preventDefault()
    if (!this.selectedTypeId()) {
      this.error.set('Please select a battery type.')
      return
    }
    this.error.set(null)
    const created = await this.create
      .run({ battery_type: this.selectedTypeId(), name: this.name().trim() || undefined })
      .catch(() => null)
    if (created) await this.router.navigate(['/batteries', created.id])
  }

  protected cancel() {
    void this.router.navigate(['/batteries'])
  }
}
