import { Component, computed, inject, input, linkedSignal } from '@angular/core'
import { form, FormField, FormRoot, validate } from '@angular/forms/signals'
import { rxResource } from '@angular/core/rxjs-interop'
import { Router } from '@angular/router'
import { BatteryTypesService } from '@/api/battery-types.service'
import { FormTypesService } from '@/api/form-types.service'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'

@Component({
  imports: [FormField, FormRoot, ButtonDirective, FORM_FIELDS],
  template: `
    @if (batteryType.isLoading() && !batteryType.hasValue()) {
      <div class="h-32 animate-pulse rounded-lg bg-[var(--color-muted)]"></div>
    } @else if (!batteryType.hasValue()) {
      <p class="text-[var(--color-muted-foreground)]">Battery type not found.</p>
    } @else {
      <div class="mx-auto max-w-xl space-y-6">
        <h1 class="text-2xl font-semibold">Edit Battery Type</h1>
        <form class="space-y-4" [formRoot]="form">
          <div class="space-y-1.5">
            <label appLabel for="title">Title</label>
            <input appInput id="title" [formField]="form.title" />
          </div>
          <div class="space-y-1.5">
            <label appLabel for="description">Description (optional)</label>
            <textarea
              appTextarea
              id="description"
              rows="2"
              [formField]="form.description"
            ></textarea>
          </div>

          <div class="space-y-2">
            <label appLabel for="add-type-select">Form Types (in order)</label>
            @if (selectedIds().length === 0) {
              <p class="text-sm text-[var(--color-muted-foreground)]">No surveys added yet.</p>
            } @else {
              <div class="space-y-1">
                @for (qtId of selectedIds(); track qtId; let i = $index) {
                  <div
                    class="flex items-center gap-2 rounded border bg-[var(--color-card)] px-3 py-2 text-sm"
                  >
                    <span class="flex-1">{{ titleOf(qtId) }}</span>
                    <button
                      appButton
                      type="button"
                      size="sm"
                      variant="outline"
                      (click)="move(i, -1)"
                    >
                      ↑
                    </button>
                    <button
                      appButton
                      type="button"
                      size="sm"
                      variant="outline"
                      (click)="move(i, 1)"
                    >
                      ↓
                    </button>
                    <button
                      appButton
                      type="button"
                      size="sm"
                      variant="destructive"
                      (click)="removeAt(i)"
                    >
                      Remove
                    </button>
                  </div>
                }
              </div>
            }

            @if (availableToAdd().length > 0) {
              <div class="flex items-center gap-2">
                <select
                  id="add-type-select"
                  class="flex-1 rounded-md border border-[var(--color-border)] bg-[var(--color-card)] px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-[var(--color-primary)]"
                  #addSelect
                  (change)="add(addSelect.value); addSelect.value = ''"
                >
                  <option value="">Add a survey…</option>
                  @for (t of availableToAdd(); track t.id) {
                    <option [value]="t.id">{{ t.title }}</option>
                  }
                </select>
              </div>
            }
          </div>

          @if (update.error()) {
            <p class="text-xs text-red-500">Failed to save. Please try again.</p>
          }
          <div class="flex gap-2">
            <button appButton type="submit" [disabled]="form().invalid() || update.pending()">
              {{ update.pending() ? 'Saving…' : 'Save' }}
            </button>
            <button appButton type="button" variant="outline" (click)="cancel()">Cancel</button>
          </div>
        </form>
      </div>
    }
  `,
})
export class BatteryTypeEditPage {
  readonly id = input.required<string>()
  private api = inject(BatteryTypesService)
  private typesApi = inject(FormTypesService)
  private router = inject(Router)

  protected readonly batteryType = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  })
  private readonly typesResource = rxResource({ stream: () => this.typesApi.list() })
  private readonly allTypes = computed(() =>
    this.typesResource.hasValue() ? this.typesResource.value() : [],
  )
  private readonly loaded = computed(() =>
    this.batteryType.hasValue() ? this.batteryType.value() : undefined,
  )

  // Editable copies that reset when the loaded battery type changes.
  protected readonly model = linkedSignal(() => ({
    title: this.loaded()?.title ?? '',
    description: this.loaded()?.description ?? '',
  }))
  protected readonly form = form(
    this.model,
    (p) => {
      validate(p.title, ({ value }) =>
        value().trim() ? undefined : { kind: 'required', message: 'Title is required' },
      )
    },
    { submission: { action: () => this.save() } },
  )
  protected readonly selectedIds = linkedSignal(() => this.loaded()?.formTypeIds ?? [])

  protected readonly availableToAdd = computed(() =>
    this.allTypes().filter((t) => !this.selectedIds().includes(t.id)),
  )
  protected readonly update = mutation(
    (payload: { title: string; description?: string; formTypeIds: string[] }) =>
      this.api.update(this.id(), payload),
  )

  protected titleOf(id: string) {
    return this.allTypes().find((t) => t.id === id)?.title ?? id
  }

  protected add(id: string) {
    if (id && !this.selectedIds().includes(id)) this.selectedIds.update((ids) => [...ids, id])
  }

  protected removeAt(index: number) {
    this.selectedIds.update((ids) => ids.filter((_, i) => i !== index))
  }

  protected move(index: number, by: -1 | 1) {
    const target = index + by
    this.selectedIds.update((ids) => {
      if (target < 0 || target >= ids.length) return ids
      const next = [...ids]
      ;[next[index], next[target]] = [next[target], next[index]]
      return next
    })
  }

  private async save() {
    const { title, description } = this.model()
    const ok = await this.update
      .run({
        title: title.trim(),
        description: description.trim() || undefined,
        formTypeIds: this.selectedIds(),
      })
      .then(() => true)
      .catch(() => false)
    if (ok) await this.router.navigate(['/battery-types'])
    return undefined
  }

  protected cancel() {
    void this.router.navigate(['/battery-types'])
  }
}
