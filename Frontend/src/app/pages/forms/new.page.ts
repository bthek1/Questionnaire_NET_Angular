import { Component, computed, inject, input, linkedSignal } from '@angular/core'
import { form, FormField, FormRoot, required } from '@angular/forms/signals'
import { rxResource } from '@angular/core/rxjs-interop'
import { Router } from '@angular/router'
import { FormTypesService } from '@/api/form-types.service'
import { FormsService } from '@/api/forms.service'
import { mutation } from '@shared/lib/mutation'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'

@Component({
  imports: [FormField, FormRoot, ButtonDirective, FORM_FIELDS],
  template: `
    <div class="mx-auto max-w-md space-y-6">
      <h1 class="text-2xl font-semibold">New Deployment</h1>
      <form class="space-y-4" [formRoot]="form">
        <div class="space-y-1.5">
          <label appLabel for="type">Form Type</label>
          @if (types.isLoading() && !types.hasValue()) {
            <div class="h-9 animate-pulse rounded-md bg-[var(--color-muted)]"></div>
          } @else {
            <select
              id="type"
              class="w-full rounded-md border border-[var(--color-border)] bg-[var(--color-card)] px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-[var(--color-primary)]"
              [formField]="form.typeId"
            >
              <option value="">Select a type…</option>
              @for (t of choices(); track t.id) {
                <option [value]="t.id" [selected]="t.id === model().typeId">
                  {{ t.title }}{{ t.isPublic ? '' : ' (private)' }}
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
            aria-describedby="name-hint"
            placeholder="e.g. Spring survey 2026"
            [formField]="form.name"
          />
          <p id="name-hint" class="text-xs text-[var(--color-muted-foreground)]">
            @if (!isPrivate()) {
              Anyone can see this name, the form type and the status, without an account.
            }
            Do not enter a person's name.
          </p>
        </div>
        @if (isPrivate()) {
          <p class="text-xs text-[var(--color-muted-foreground)]">
            This form type is private. Only signed-in users of your organisation can open the form.
            The share link does not work for anyone else.
          </p>
        } @else {
          <p class="text-xs text-[var(--color-muted-foreground)]">
            Anyone can open this form and change its answers, without an account, until it is
            submitted. After that, only your organisation can read the answers.
          </p>
        }
        @if (typeError(); as error) {
          <p class="text-xs text-red-500">{{ error }}</p>
        }
        @if (create.error()) {
          <p class="text-xs text-red-500">Failed to create. Please try again.</p>
        }
        <div class="flex justify-end gap-3">
          <button appButton type="button" variant="outline" (click)="cancel()">Cancel</button>
          <button appButton type="submit" [disabled]="create.pending()">
            {{ create.pending() ? 'Creating…' : 'Create' }}
          </button>
        </div>
      </form>
    </div>
  `,
})
export class NewFormPage {
  /** Optional ?typeId= preselection. */
  readonly typeId = input<string | undefined>(undefined)
  private api = inject(FormsService)
  private router = inject(Router)
  private typesApi = inject(FormTypesService)
  protected readonly types = rxResource({ stream: () => this.typesApi.options() })
  protected readonly choices = computed(() => (this.types.hasValue() ? this.types.value() : []))
  protected readonly model = linkedSignal(() => ({
    typeId: this.typeId() ?? '',
    name: '',
  }))
  protected readonly form = form(
    this.model,
    (p) => required(p.typeId, { message: 'Please select a form type.' }),
    { submission: { action: () => this.save() } },
  )
  protected readonly typeError = computed(() =>
    this.form.typeId().touched() ? (this.form.typeId().errors()[0]?.message ?? '') : '',
  )
  protected readonly isPrivate = computed(() =>
    this.choices().some((t) => t.id === this.model().typeId && !t.isPublic),
  )
  protected readonly create = mutation(this.api.create.bind(this.api))

  private async save() {
    const { typeId, name } = this.model()
    const created = await this.create
      .run({ formTypeId: typeId, name: name.trim() || undefined })
      .catch(() => null)
    if (created) await this.router.navigate(['/forms'])
    return undefined
  }

  protected cancel() {
    void this.router.navigate(['/forms'])
  }
}
