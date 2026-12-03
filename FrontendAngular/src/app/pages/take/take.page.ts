import { Component, computed, inject, input, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { QuestionnairesService } from '@/api/questionnaires.service'
import { evaluateMetrics } from '@/lib/metrics'
import { mutation } from '@/lib/mutation'
import { SurveyRenderer } from '@/survey/survey-renderer'

@Component({
  imports: [SurveyRenderer],
  templateUrl: './take.page.html',
})
export class TakePage {
  /** The share token from /take/:id. */
  readonly id = input.required<string>()
  private api = inject(QuestionnairesService)

  protected readonly instance = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.getByToken(params),
  })
  private readonly prior = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.priorAnswers(params),
  })
  protected readonly priorAnswers = computed(() =>
    this.prior.hasValue() ? this.prior.value() : undefined,
  )
  protected readonly submit = mutation(
    (answers: Record<string, unknown>, metrics: Record<string, unknown>) =>
      this.api.submitAnswers(this.id(), answers, metrics),
  )
  protected readonly submitted = signal(false)

  protected async onComplete(data: object) {
    const answers = data as Record<string, unknown>
    const json = this.instance.value()?.questionnaireType?.questionnaireJson
    const metrics = Object.fromEntries(
      (json ? evaluateMetrics(json, answers) : []).map((m) => [m.name, m.value]),
    )
    await this.submit.run(answers, metrics).catch(() => undefined)
    if (this.submit.success()) this.submitted.set(true)
  }
}
