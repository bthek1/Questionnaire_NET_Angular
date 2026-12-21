import { Component, computed, inject, input, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { firstValueFrom } from 'rxjs'
import { PublicService } from '@/api/public.service'
import { evaluateMetrics } from '@/lib/metrics'
import { mutation } from '@shared/lib/mutation'
import { RecordedSurvey } from '@/survey/recorded-survey'
import { ButtonDirective } from '@shared/ui/button'
import { NotFoundHint } from '@/ui/not-found-hint'

@Component({
  imports: [RouterLink, ButtonDirective, NotFoundHint, RecordedSurvey],
  templateUrl: './take.page.html',
})
export class TakePage {
  /** From /o/:tenant/take/:token. */
  readonly tenant = input.required<string>()
  readonly token = input.required<string>()
  protected readonly link = computed(() => ({ tenant: this.tenant(), token: this.token() }))
  private api = inject(PublicService)

  protected readonly instance = rxResource({
    params: () => this.link(),
    stream: ({ params }) => this.api.getForm(params),
  })
  protected readonly prior = rxResource({
    params: () => this.link(),
    stream: ({ params }) => this.api.priorAnswers(params),
  })
  protected readonly priorAnswers = computed(() =>
    this.prior.hasValue() ? this.prior.value() : undefined,
  )
  protected readonly submit = mutation(
    (answers: Record<string, unknown>, metrics: Record<string, unknown>) =>
      this.api.submitAnswers(this.link(), answers, metrics),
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
    const form = await firstValueFrom(this.api.getForm(this.link())).catch(() => null)
    if (form?.submittedAt) this.instance.set(form)
  }
}
