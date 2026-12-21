import { Component, computed, inject, input } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { FormsService } from '@/api/forms.service'
import { localDate } from '@/lib/format'
import { FORM_STATUS_LABEL, formStatus } from '@/lib/form-status'
import { evaluateMetrics, metricsFromStored, type MetricResult } from '@/lib/metrics'
import { ButtonDirective } from '@shared/ui/button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'

@Component({
  imports: [RouterLink, ButtonDirective, Skeleton, StatusBadge],
  templateUrl: './results.page.html',
})
export class ResultsPage {
  readonly id = input.required<string>()
  private api = inject(FormsService)
  protected readonly localDate = localDate
  protected readonly formStatus = formStatus
  protected readonly statusLabel = FORM_STATUS_LABEL
  protected readonly instance = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  })

  protected readonly metrics = computed((): MetricResult[] => {
    if (!this.instance.hasValue()) return []
    const q = this.instance.value()
    // Prefer the snapshot taken at submit time. The API sends {} before submit,
    // so fall back to the live type definition then.
    const hasSnapshot = Object.keys(q.surveyJsonSnapshot).length > 0
    const json = hasSnapshot ? q.surveyJsonSnapshot : q.formType.formJson
    if (!json || !q.answers) return []
    if (q.metrics && Object.keys(q.metrics).length > 0) return metricsFromStored(json, q.metrics)
    return evaluateMetrics(json, q.answers)
  })

  protected readonly pdfUrl = computed(() => `/api/forms/${this.id()}/pdf`)
}
