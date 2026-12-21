import { Component, inject, signal } from '@angular/core'
import { form, FormField, FormRoot, validate } from '@angular/forms/signals'
import { Router } from '@angular/router'
import { BatteryTypesService } from '@/api/battery-types.service'
import { mutation } from '@shared/lib/mutation'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'

@Component({
  imports: [FormField, FormRoot, ButtonDirective, FORM_FIELDS],
  template: `
    <div class="mx-auto max-w-md space-y-6">
      <h1 class="text-2xl font-semibold">New Battery Type</h1>
      <form class="space-y-4" [formRoot]="form">
        <div class="space-y-1.5">
          <label appLabel for="title">Title</label>
          <input
            appInput
            id="title"
            placeholder="e.g. Onboarding Assessment"
            [formField]="form.title"
          />
        </div>
        <div class="space-y-1.5">
          <label appLabel for="description">Description (optional)</label>
          <textarea
            appTextarea
            id="description"
            rows="3"
            placeholder="Brief description…"
            [formField]="form.description"
          ></textarea>
        </div>
        @if (create.error()) {
          <p class="text-xs text-red-500">Failed to create. Please try again.</p>
        }
        <div class="flex gap-2">
          <button appButton type="submit" [disabled]="form().invalid() || create.pending()">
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
  protected readonly model = signal({ title: '', description: '' })
  protected readonly form = form(
    this.model,
    (p) => {
      validate(p.title, ({ value }) =>
        value().trim() ? undefined : { kind: 'required', message: 'Title is required' },
      )
    },
    { submission: { action: () => this.save() } },
  )
  protected readonly create = mutation(this.api.create.bind(this.api))

  private async save() {
    const { title, description } = this.model()
    const created = await this.create
      .run({
        title: title.trim(),
        description: description.trim() || undefined,
        formTypeIds: [],
      })
      .catch(() => null)
    if (created) await this.router.navigate(['/battery-types', created.id])
    return undefined
  }

  protected cancel() {
    void this.router.navigate(['/battery-types'])
  }
}
