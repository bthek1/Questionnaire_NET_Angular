import { Component, computed, inject, input, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { form, FormField, FormRoot, maxLength, required } from '@angular/forms/signals'
import { Router, RouterLink } from '@angular/router'
import type { Observable } from 'rxjs'
import { PublicService } from '@/api/public.service'
import { CreatedInstances } from '@/lib/created-instances'
import { mutation } from '@shared/lib/mutation'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'
import { RecordingNotice } from '@/ui/recording-notice'

/** A visitor creates a form or battery of a public type: of one organisation, or of any. */
@Component({
  imports: [FormField, FormRoot, RouterLink, ButtonDirective, RecordingNotice, FORM_FIELDS],
  template: `
    <div class="mx-auto max-w-md space-y-6">
      <h1 class="text-2xl font-semibold">{{ kind() === 'form' ? 'New Form' : 'New Battery' }}</h1>
      @if (types.error()) {
        <div class="rounded-lg border border-dashed p-12 text-center">
          <p role="alert" class="mb-4 text-red-600">Could not load the types.</p>
          <button appButton variant="outline" type="button" (click)="types.reload()">
            Try again
          </button>
        </div>
      } @else if (types.hasValue() && types.value().length === 0) {
        <p
          class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
        >
          There are no {{ kind() }} types to choose from yet.
        </p>
      } @else {
        <form class="space-y-4" [formRoot]="form">
          <div class="space-y-1.5">
            <label appLabel for="type">{{
              kind() === 'form' ? 'Form Type' : 'Battery Type'
            }}</label>
            @if (!types.hasValue()) {
              <div class="h-9 animate-pulse rounded-md bg-[var(--color-muted)]"></div>
            } @else {
              <select
                id="type"
                class="w-full rounded-md border border-[var(--color-border)] bg-[var(--color-card)] px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-[var(--color-primary)]"
                [formField]="form.typeId"
              >
                <option value="">Select a type…</option>
                @for (t of types.value(); track t.id) {
                  <option [value]="t.id">{{ t.title }}</option>
                }
              </select>
            }
            @if (typeError(); as error) {
              <p class="text-xs text-red-600">{{ error }}</p>
            }
          </div>
          <div class="space-y-1.5">
            <label appLabel for="name">Name (optional)</label>
            <input appInput id="name" aria-describedby="name-hint" [formField]="form.name" />
            <p id="name-hint" class="text-xs text-[var(--color-muted-foreground)]">
              Anyone can see this name, the type and the status. Do not enter a person's name.
            </p>
          </div>
          <p class="text-xs text-[var(--color-muted-foreground)]">
            Anyone can open {{ kind() === 'form' ? 'this form' : 'the forms in this battery' }} and
            change the answers until they are submitted. After that, only the owner of the type can
            read them.
            @if (kind() === 'battery') {
              You can come back to this battery only from this browser.
            }
          </p>
          <app-recording-notice />
          @if (create.error(); as error) {
            <p role="alert" class="text-sm text-red-600">{{ error.message }}</p>
          }
          <div class="flex justify-end gap-3">
            <a appButton variant="outline" [routerLink]="list()">Cancel</a>
            <button appButton type="submit" [disabled]="create.pending()">
              {{ create.pending() ? 'Creating…' : 'Create' }}
            </button>
          </div>
        </form>
      }
    </div>
  `,
})
export class NewInstancePage {
  /** From /o/:tenant/... Not set at /forms/new and /batteries/new. */
  readonly tenant = input<string>()
  /** From the route data. */
  readonly kind = input.required<'form' | 'battery'>()
  private api = inject(PublicService)
  private router = inject(Router)
  private created = inject(CreatedInstances)

  protected readonly list = computed(
    () =>
      `${this.tenant() ? `/o/${this.tenant()}` : ''}/${this.kind() === 'form' ? 'forms' : 'batteries'}`,
  )
  protected readonly types = rxResource({
    params: () => ({ tenant: this.tenant(), kind: this.kind() }),
    stream: ({ params: { tenant, kind } }) =>
      kind === 'form' ? this.api.formTypes(tenant) : this.api.batteryTypes(tenant),
  })
  protected readonly model = signal({ typeId: '', name: '' })
  protected readonly form = form(
    this.model,
    (p) => {
      required(p.typeId, { message: 'Please select a type.' })
      maxLength(p.name, 255)
    },
    { submission: { action: () => this.save() } },
  )
  protected readonly typeError = computed(() =>
    this.form.typeId().touched() ? (this.form.typeId().errors()[0]?.message ?? '') : '',
  )
  protected readonly create = mutation(
    (
      tenant: string,
      typeId: string,
      name?: string,
    ): Observable<{ id: string; shareToken: string }> =>
      this.kind() === 'form'
        ? this.api.createForm(tenant, { formTypeId: typeId, name })
        : this.api.createBattery(tenant, { batteryTypeId: typeId, name }),
  )

  private async save() {
    const { typeId, name } = this.model()
    const type = this.types.value()?.find((t) => t.id === typeId)
    if (!type) return undefined
    const instance = await this.create
      .run(type.tenantId, typeId, name.trim() || undefined)
      .catch(() => null)
    if (instance) {
      this.created.add(instance)
      await this.router.navigate([this.list()])
    }
    return undefined
  }
}
