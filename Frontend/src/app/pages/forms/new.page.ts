import { Component, computed, inject, input, linkedSignal } from '@angular/core'
import { form, FormField, FormRoot, required } from '@angular/forms/signals'
import { rxResource } from '@angular/core/rxjs-interop'
import { Router } from '@angular/router'
import { FormTypesService } from '@/api/form-types.service'
import { FormsService } from '@/api/forms.service'
import { CreatedInstances } from '@/lib/created-instances'
import { mutation } from '@/lib/mutation'
import { typeChoices } from '@/lib/type-choices'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'
import { RecordingNotice } from '@/ui/recording-notice'

@Component({
  imports: [FormField, FormRoot, ButtonDirective, RecordingNotice, FORM_FIELDS],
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
              @for (t of choices().own; track t.id) {
                <option [value]="t.id" [selected]="t.id === model().typeId">
                  {{ t.title }}{{ t.isPublic ? '' : ' (private)' }}
                </option>
              }
              @if (choices().others.length) {
                <optgroup label="Public types of other organisations">
                  @for (t of choices().others; track t.id) {
                    <option [value]="t.id" [selected]="t.id === model().typeId">
                      {{ t.title }}
                    </option>
                  }
                </optgroup>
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
        @if (other()) {
          <p class="text-xs text-[var(--color-muted-foreground)]">
            This type belongs to another organisation, and so will the form. Anyone can open it and
            change the answers until it is submitted. After that, only that organisation can read
            them. It is not in your list, so keep its link.
          </p>
          <app-recording-notice />
        } @else if (isPrivate()) {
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
  private createdInstances = inject(CreatedInstances)
  private typesApi = inject(FormTypesService)
  protected readonly types = rxResource({ stream: () => typeChoices(this.typesApi) })
  protected readonly choices = computed(() =>
    this.types.hasValue() ? this.types.value() : { own: [], others: [] },
  )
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
  protected readonly other = computed(() =>
    this.choices().others.some((t) => t.id === this.model().typeId),
  )
  protected readonly isPrivate = computed(() =>
    this.choices().own.some((t) => t.id === this.model().typeId && !t.isPublic),
  )
  protected readonly create = mutation(this.api.create.bind(this.api))

  private async save() {
    const { typeId, name } = this.model()
    const other = this.other()
    const created = await this.create
      .run({ formTypeId: typeId, name: name.trim() || undefined })
      .catch(() => null)
    if (created && other) {
      // The form is in the other organisation's list, so the share link is the only way to it.
      this.createdInstances.add(created)
      await this.router.navigate(['/take', created.shareToken])
    } else if (created) await this.router.navigate(['/forms'])
    return undefined
  }

  protected cancel() {
    void this.router.navigate(['/forms'])
  }
}
