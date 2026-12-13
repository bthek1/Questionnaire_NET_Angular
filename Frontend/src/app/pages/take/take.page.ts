import { Component, computed, inject, input, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { firstValueFrom } from 'rxjs'
import { FormsService } from '@/api/forms.service'
import { evaluateMetrics } from '@/lib/metrics'
import { mutation } from '@/lib/mutation'
import { RecordedSurvey } from '@/survey/recorded-survey'
import { ButtonDirective } from '@/ui/button'
import { NotFoundHint } from '@/ui/not-found-hint'

@Component({
  imports: [RouterLink, ButtonDirective, NotFoundHint, RecordedSurvey],
  templateUrl: './take.page.html',
})
export class TakePage {
  /** The share token from /take/:id. */
  readonly id = input.required<string>()
  private api = inject(FormsService)

  protected readonly instance = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.getByToken(params),
  })
  protected readonly prior = rxResource({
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
    const json = this.instance.value()?.formType?.formJson
    const metrics = Object.fromEntries(
      (json ? evaluateMetrics(json, answers) : []).map((m) => [m.name, m.value]),
    )
    await this.submit.run(answers, metrics).catch(() => undefined)
    if (this.submit.success()) return this.submitted.set(true)
    // Someone else may have submitted the form first; then a retry can never succeed.
    const form = await firstValueFrom(this.api.getByToken(this.id())).catch(() => null)
    if (form?.submittedAt) this.instance.set(form)
  }
}
