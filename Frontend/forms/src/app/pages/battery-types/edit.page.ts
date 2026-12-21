import { Component, computed, inject, input, linkedSignal } from '@angular/core'
import { form, FormField, FormRoot, validate } from '@angular/forms/signals'
import { rxResource } from '@angular/core/rxjs-interop'
import { Router, RouterLink } from '@angular/router'
import { BatteryTypesService } from '@/api/battery-types.service'
import { FormTypesService } from '@/api/form-types.service'
import { mutation } from '@shared/lib/mutation'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'
import { PrivateBadge } from '@/ui/private-badge'

@Component({
  imports: [FormField, FormRoot, RouterLink, ButtonDirective, PrivateBadge, FORM_FIELDS],
  templateUrl: './edit.page.html',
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
  private readonly typesResource = rxResource({ stream: () => this.typesApi.options() })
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
    (payload: { title: string; description: string; formTypeIds: string[] }) =>
      this.api.update(this.id(), payload),
  )

  protected titleOf(id: string) {
    return this.allTypes().find((t) => t.id === id)?.title ?? id
  }

  protected isPrivate(id: string) {
    return this.allTypes().some((t) => t.id === id && !t.isPublic)
  }
  protected readonly anyPrivate = computed(() =>
    this.selectedIds().some((id) => this.isPrivate(id)),
  )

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
        // An empty string clears the description; undefined would leave it unchanged.
        description: description.trim(),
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
