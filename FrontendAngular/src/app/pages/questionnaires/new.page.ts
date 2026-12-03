import { Component, inject, input, linkedSignal, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { Router } from '@angular/router'
import { QuestionnaireTypesService } from '@/api/questionnaire-types.service'
import { QuestionnairesService } from '@/api/questionnaires.service'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'

@Component({
  imports: [ButtonDirective, FORM_FIELDS],
  template: `
    <div class="mx-auto max-w-md space-y-6">
      <h1 class="text-2xl font-semibold">New Deployment</h1>
      <form class="space-y-4" (submit)="submit($event)">
        <div class="space-y-1.5">
          <label appLabel for="type">Questionnaire Type</label>
          @if (types.isLoading() && !types.hasValue()) {
            <div class="h-9 animate-pulse rounded-md bg-[var(--color-muted)]"></div>
          } @else {
            <select
              id="type"
              class="w-full rounded-md border border-[var(--color-border)] bg-[var(--color-card)] px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-[var(--color-primary)]"
              (change)="selectedTypeId.set($any($event.target).value)"
            >
              <option value="">Select a type…</option>
              @for (t of types.hasValue() ? types.value() : []; track t.id) {
                <option [value]="t.id" [selected]="t.id === selectedTypeId()">{{ t.title }}</option>
              }
            </select>
          }
        </div>
        <div class="space-y-1.5">
          <label appLabel for="name">Name (optional)</label>
          <input
            appInput
            id="name"
            placeholder="e.g. John Doe – April 2026"
            [value]="name()"
            (input)="name.set($any($event.target).value)"
          />
        </div>
        @if (error()) {
          <p class="text-xs text-red-500">{{ error() }}</p>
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
export class NewQuestionnairePage {
  /** Optional ?typeId= preselection. */
  readonly typeId = input<string | undefined>(undefined)
  private api = inject(QuestionnairesService)
  private router = inject(Router)
  private typesApi = inject(QuestionnaireTypesService)
  protected readonly types = rxResource({ stream: () => this.typesApi.list() })
  protected readonly selectedTypeId = linkedSignal(() => this.typeId() ?? '')
  protected readonly name = signal('')
  protected readonly error = signal<string | null>(null)
  protected readonly create = mutation(this.api.create.bind(this.api))

  protected async submit(event: Event) {
    event.preventDefault()
    if (!this.selectedTypeId()) {
      this.error.set('Please select a questionnaire type.')
      return
    }
    this.error.set(null)
    const ok = await this.create
      .run({ questionnaireTypeId: this.selectedTypeId(), name: this.name().trim() || undefined })
      .then(() => true)
      .catch(() => false)
    if (ok) await this.router.navigate(['/questionnaires'])
  }

  protected cancel() {
    void this.router.navigate(['/questionnaires'])
  }
}
