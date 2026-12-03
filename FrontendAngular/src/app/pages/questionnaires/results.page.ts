import { Component, computed, inject, input } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { QuestionnairesService } from '@/api/questionnaires.service'
import { localDate } from '@/lib/format'
import { evaluateMetrics, metricsFromStored, type MetricResult } from '@/lib/metrics'
import { ButtonDirective } from '@/ui/button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'

@Component({
  imports: [RouterLink, ButtonDirective, Skeleton, StatusBadge],
  template: `
    @if (instance.isLoading() && !instance.hasValue()) {
      <app-skeleton />
    } @else if (!instance.hasValue()) {
      <div class="flex min-h-[40vh] items-center justify-center">
        <p class="text-red-600">Questionnaire not found.</p>
      </div>
    } @else {
      @let q = instance.value();
      <div class="space-y-6">
        <div class="flex flex-wrap items-center gap-3">
          <a appButton size="sm" variant="outline" routerLink="/questionnaires">← Back</a>
          <h1 class="text-2xl font-semibold">
            {{ q.questionnaireType?.title ?? 'Results' }}{{ q.name ? ' — ' + q.name : '' }}
          </h1>
          <app-status-badge [done]="!!q.submittedAt">{{
            q.submittedAt ? 'Submitted ' + localDate(q.submittedAt) : 'Pending'
          }}</app-status-badge>
          @if (q.submittedAt) {
            <button appButton size="sm" variant="outline" type="button" (click)="downloadPdf()">
              Download PDF
            </button>
          }
        </div>

        @if (metrics().length === 0) {
          <div
            class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
          >
            <p>No metrics available.</p>
          </div>
        } @else {
          <div class="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            @for (m of metrics(); track m.name) {
              <div class="rounded-lg border bg-[var(--color-card)] px-6 py-5 shadow-sm">
                <p class="mb-1 text-sm text-[var(--color-muted-foreground)]">{{ m.label }}</p>
                <p class="text-3xl font-bold text-[var(--color-primary)]">
                  {{ m.value !== null && m.value !== undefined ? '' + m.value : '—' }}
                </p>
              </div>
            }
          </div>
        }
      </div>
    }
  `,
})
export class ResultsPage {
  readonly id = input.required<string>()
  private api = inject(QuestionnairesService)
  protected readonly localDate = localDate
  protected readonly instance = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  })

  protected readonly metrics = computed((): MetricResult[] => {
    if (!this.instance.hasValue()) return []
    const q = this.instance.value()
    // Prefer the snapshot taken at submit time; fall back to the live type definition.
    const json = q.surveyJsonSnapshot ?? q.questionnaireType?.questionnaireJson
    if (!json || !q.answers) return []
    if (q.metrics && Object.keys(q.metrics).length > 0) return metricsFromStored(json, q.metrics)
    return evaluateMetrics(json, q.answers)
  })

  protected downloadPdf() {
    window.open(`/api/questionnaires/${this.id()}/pdf/`)
  }
}
