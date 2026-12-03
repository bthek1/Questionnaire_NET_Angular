import { Component, inject, signal } from '@angular/core'
import { Router } from '@angular/router'
import { BatteryTypesService } from '@/api/battery-types.service'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'

@Component({
  imports: [ButtonDirective, FORM_FIELDS],
  template: `
    <div class="mx-auto max-w-md space-y-6">
      <h1 class="text-2xl font-semibold">New Battery Type</h1>
      <form class="space-y-4" (submit)="submit($event)">
        <div class="space-y-1.5">
          <label appLabel for="title">Title</label>
          <input
            appInput
            id="title"
            required
            placeholder="e.g. Onboarding Assessment"
            [value]="title()"
            (input)="title.set($any($event.target).value)"
          />
        </div>
        <div class="space-y-1.5">
          <label appLabel for="description">Description (optional)</label>
          <textarea
            appTextarea
            id="description"
            rows="3"
            placeholder="Brief description…"
            [value]="description()"
            (input)="description.set($any($event.target).value)"
          ></textarea>
        </div>
        @if (create.error()) {
          <p class="text-xs text-red-500">Failed to create. Please try again.</p>
        }
        <div class="flex gap-2">
          <button appButton type="submit" [disabled]="!title().trim() || create.pending()">
            {{ create.pending() ? 'Creating…' : 'Create & Add Surveys' }}
          </button>
          <button appButton type="button" variant="outline" (click)="cancel()">Cancel</button>
        </div>
      </form>
    </div>
  `,
})
export class NewBatteryTypePage {
  private api = inject(BatteryTypesService)
  private router = inject(Router)
  protected readonly title = signal('')
  protected readonly description = signal('')
  protected readonly create = mutation(this.api.create.bind(this.api))

  protected async submit(event: Event) {
    event.preventDefault()
    const title = this.title().trim()
    if (!title) return
    const created = await this.create
      .run({
        title,
        description: this.description().trim() || undefined,
        questionnaireTypeIds: [],
      })
      .catch(() => null)
    if (created) await this.router.navigate(['/battery-types', created.id])
  }

  protected cancel() {
    void this.router.navigate(['/battery-types'])
  }
}
