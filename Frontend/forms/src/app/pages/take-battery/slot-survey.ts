import { Component, computed, inject, input, output } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { PublicService } from '@/api/public.service'
import { evaluateMetrics } from '@/lib/metrics'
import { mutation } from '@shared/lib/mutation'
import { RecordedSurvey } from '@/survey/recorded-survey'
import type { BatterySlot } from '@/types'

/** One battery slot: loads its form by token and submits it. */
@Component({
  selector: 'app-slot-survey',
  imports: [RecordedSurvey],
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
      <!-- One log per slot: each slot is its own form with its own share token. -->
      <app-recorded-survey
        [surveyJson]="json"
        [link]="link()"
        (complete)="onComplete($event)"
        (submittedElsewhere)="submitted.emit()"
      />
    } @else {
      <p class="text-red-600">Survey has no questions.</p>
    }
  `,
})
export class SlotSurvey {
  readonly tenant = input.required<string>()
  readonly slot = input.required<BatterySlot>()
  readonly submitted = output()
  private api = inject(PublicService)

  private readonly token = computed(() => this.slot().shareToken)
  protected readonly link = computed(() => ({ tenant: this.tenant(), token: this.token() }))
  protected readonly instance = rxResource({
    params: () => this.link(),
    stream: ({ params }) => this.api.getForm(params),
  })
  protected readonly json = computed(() =>
    this.instance.hasValue() ? this.instance.value().formType?.formJson : undefined,
  )
  protected readonly submit = mutation(
    (answers: Record<string, unknown>, metrics: Record<string, unknown>) =>
      this.api.submitAnswers(this.link(), answers, metrics),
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
