import { Component, computed, inject, input, output } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { BatteriesService } from '@/api/batteries.service'
import { QuestionnairesService } from '@/api/questionnaires.service'
import { evaluateMetrics } from '@/lib/metrics'
import { mutation } from '@/lib/mutation'
import { SurveyRenderer } from '@/survey/survey-renderer'
import type { BatterySlot } from '@/types'

/** One battery slot: loads its questionnaire by token and submits it. */
@Component({
  selector: 'app-slot-survey',
  imports: [SurveyRenderer],
  template: `
    @if (instance.isLoading() && !instance.hasValue()) {
      <div class="flex min-h-[40vh] items-center justify-center">
        <span class="text-[var(--color-muted-foreground)]">Loading survey…</span>
      </div>
    } @else if (!instance.hasValue()) {
      <p class="text-red-600">Failed to load survey.</p>
    } @else if (submit.pending() || submit.success()) {
      <div class="flex min-h-[40vh] items-center justify-center">
        <span class="text-[var(--color-muted-foreground)]">Submitting…</span>
      </div>
    } @else if (json(); as json) {
      <app-survey-renderer [surveyJson]="json" (complete)="onComplete($event)" />
    } @else {
      <p class="text-red-600">Survey has no questions.</p>
    }
  `,
})
export class SlotSurvey {
  readonly slot = input.required<BatterySlot>()
  readonly submitted = output()
  private api = inject(QuestionnairesService)

  protected readonly instance = rxResource({
    params: () => this.slot().shareToken,
    stream: ({ params }) => this.api.getByToken(params),
  })
  protected readonly json = computed(() =>
    this.instance.hasValue() ? this.instance.value().questionnaireType?.questionnaireJson : undefined,
  )
  protected readonly submit = mutation(
    (answers: Record<string, unknown>, metrics: Record<string, unknown>) =>
      this.api.submitAnswers(this.slot().shareToken, answers, metrics),
  )

  protected async onComplete(data: object) {
    const answers = data as Record<string, unknown>
    const json = this.json()
    const metrics = Object.fromEntries(
      (json ? evaluateMetrics(json, answers) : []).map((m) => [m.name, m.value]),
    )
    await this.submit.run(answers, metrics).catch(() => undefined)
    if (this.submit.success()) this.submitted.emit()
  }
}

@Component({
  imports: [SlotSurvey],
  template: `
    @if (battery.isLoading() && !battery.hasValue()) {
      <div class="flex min-h-[50vh] items-center justify-center">
        <span class="text-[var(--color-muted-foreground)]">Loading battery…</span>
      </div>
    } @else if (!battery.hasValue()) {
      <div class="flex min-h-[50vh] flex-col items-center justify-center gap-4">
        <p class="font-medium text-red-600">Battery not found.</p>
        <p class="text-sm text-[var(--color-muted-foreground)]">
          The link may be invalid or the battery has been removed.
        </p>
      </div>
    } @else if (current(); as slot) {
      <div class="space-y-4">
        <div
          class="flex items-center justify-between rounded-lg border bg-[var(--color-card)] px-4 py-3"
        >
          <span class="text-sm font-medium">Survey {{ completed() + 1 }} of {{ total() }}</span>
          <span class="text-sm text-[var(--color-muted-foreground)]">
            {{ slot.questionnaireTypeName }}
          </span>
        </div>
        <!-- A one-item loop tracked by token gives each slot a fresh component, like a React key. -->
        @for (s of [slot]; track s.shareToken) {
          <app-slot-survey [slot]="s" (submitted)="battery.reload()" />
        }
      </div>
    } @else {
      <div class="flex min-h-[50vh] flex-col items-center justify-center gap-3 text-center">
        <h1 class="text-2xl font-semibold">All done!</h1>
        <p class="text-[var(--color-muted-foreground)]">
          Thank you — all surveys in this battery are complete.
        </p>
      </div>
    }
  `,
})
export class TakeBatteryPage {
  readonly shareToken = input.required<string>()
  private api = inject(BatteriesService)

  // Reloading after every slot, the last one included, moves the respondent to the next
  // slot or to "All done!". They never land on an owner page.
  protected readonly battery = rxResource({
    params: () => this.shareToken(),
    stream: ({ params }) => this.api.getByToken(params),
  })
  private readonly slots = computed(() =>
    this.battery.hasValue() ? this.battery.value().questionnaires : [],
  )
  private readonly unsubmitted = computed(() =>
    this.slots()
      .filter((s) => !s.submittedAt)
      .sort((a, b) => a.order - b.order),
  )
  protected readonly current = computed(() => this.unsubmitted()[0])
  protected readonly total = computed(() => this.slots().length)
  protected readonly completed = computed(() => this.total() - this.unsubmitted().length)
}
