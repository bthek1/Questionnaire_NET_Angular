import { Component, computed, inject, input, linkedSignal } from '@angular/core'
import { form, FormField, FormRoot, required } from '@angular/forms/signals'
import { rxResource } from '@angular/core/rxjs-interop'
import { Router } from '@angular/router'
import { BatteriesService } from '@/api/batteries.service'
import { BatteryTypesService } from '@/api/battery-types.service'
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
      <h1 class="text-2xl font-semibold">Deploy Battery</h1>
      <form class="space-y-4" [formRoot]="form">
        <div class="space-y-1.5">
          <label appLabel for="battery-type">Battery Type</label>
          @if (types.isLoading() && !types.hasValue()) {
            <div class="h-9 animate-pulse rounded-md bg-[var(--color-muted)]"></div>
          } @else {
            <select
              id="battery-type"
              class="w-full rounded-md border border-[var(--color-border)] bg-[var(--color-card)] px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-[var(--color-primary)]"
              [formField]="form.typeId"
            >
              <option value="">Select a battery type…</option>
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
            placeholder="e.g. Cohort A – May 2026"
            [formField]="form.name"
          />
          <p id="name-hint" class="text-xs text-[var(--color-muted-foreground)]">
            @if (!isPrivate()) {
              Anyone can see this name, the battery type and the status, without an account.
            }
            Do not enter a person's name.
          </p>
        </div>
        @if (other()) {
          <p class="text-xs text-[var(--color-muted-foreground)]">
            This type belongs to another organisation, and so will the battery. Anyone can open its
            forms and change the answers until they are submitted. After that, only that
            organisation can read them. It is not in your list, so keep its link.
          </p>
          <app-recording-notice />
        } @else if (isPrivate()) {
          <p class="text-xs text-[var(--color-muted-foreground)]">
            This battery type holds a private form type, so the battery is private. Only signed-in
            users of your organisation can open it. The share link does not work for anyone else.
          </p>
        } @else {
          <p class="text-xs text-[var(--color-muted-foreground)]">
            Anyone can open the forms in this battery and change their answers, without an account,
            until they are submitted. After that, only your organisation can read the answers.
          </p>
        }
        @if (typeError(); as error) {
          <p class="text-xs text-red-500">{{ error }}</p>
        }
        @if (create.error()) {
          <p class="text-xs text-red-500">Failed to deploy. Please try again.</p>
        }
        <div class="flex gap-2">
          <button appButton type="submit" [disabled]="!model().typeId || create.pending()">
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
  private createdInstances = inject(CreatedInstances)
  protected readonly types = rxResource({ stream: () => typeChoices(this.typesApi) })
  protected readonly choices = computed(() =>
    this.types.hasValue() ? this.types.value() : { own: [], others: [] },
  )
  protected readonly model = linkedSignal(() => ({ typeId: this.batteryTypeId() ?? '', name: '' }))
  protected readonly form = form(
    this.model,
    (p) => required(p.typeId, { message: 'Please select a battery type.' }),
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
      .run({ batteryTypeId: typeId, name: name.trim() || undefined })
      .catch(() => null)
    if (created && other) {
      // The battery is in the other organisation's list, so the share link is the only way to it.
      this.createdInstances.add(created)
      await this.router.navigate(['/take-battery', created.shareToken])
    } else if (created) await this.router.navigate(['/batteries', created.id])
    return undefined
  }

  protected cancel() {
    void this.router.navigate(['/batteries'])
  }
}
