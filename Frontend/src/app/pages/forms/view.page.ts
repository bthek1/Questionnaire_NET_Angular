import { Component, afterRenderEffect, computed, inject, input, viewChild } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { FormsService } from '@/api/forms.service'
import { localDate } from '@/lib/format'
import { SurveyRenderer } from '@/survey/survey-renderer'
import { ButtonDirective } from '@shared/ui/button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'

/** The owner reads a response: every page of the form, read-only, with its answers. */
@Component({
  imports: [RouterLink, ButtonDirective, Skeleton, StatusBadge, SurveyRenderer],
  template: `
    @if (!instance.hasValue() && instance.isLoading()) {
      <app-skeleton />
    } @else if (!instance.hasValue()) {
      <div class="flex min-h-[40vh] items-center justify-center">
        <p class="text-red-600">Form not found.</p>
      </div>
    } @else {
      @let q = instance.value();
      <div class="space-y-4">
        <div class="flex flex-wrap items-center gap-3">
          <a appButton size="sm" variant="outline" routerLink="/forms">← Back</a>
          <h1 class="text-2xl font-semibold">
            {{ q.formType?.title ?? 'Form' }}{{ q.name ? ' - ' + q.name : '' }}
          </h1>
          <app-status-badge [done]="!!q.submittedAt">{{
            q.submittedAt ? 'Submitted ' + localDate(q.submittedAt) : 'Pending'
          }}</app-status-badge>
          <a appButton size="sm" variant="outline" [routerLink]="['/forms', id(), 'results']">
            Results
          </a>
        </div>

        @if (!hasAnswers()) {
          <p
            data-testid="view-no-answers"
            class="rounded-lg border border-dashed px-4 py-2 text-sm text-[var(--color-muted-foreground)]"
          >
            No answers yet.
          </p>
        }
        @if (json(); as json) {
          <app-survey-renderer #renderer [surveyJson]="json" [readOnly]="true" />
        }
      </div>
    }
  `,
})
export class FormViewPage {
  readonly id = input.required<string>()
  private api = inject(FormsService)
  protected readonly localDate = localDate

  protected readonly instance = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  })

  protected readonly answers = computed(() =>
    this.instance.hasValue() ? (this.instance.value().answers ?? {}) : {},
  )
  protected readonly hasAnswers = computed(() => Object.keys(this.answers()).length > 0)

  // The definition the respondent submitted against; before submit, the live one.
  // Read-only mode hides the page buttons, so every page is shown at once.
  protected readonly json = computed(() => {
    if (!this.instance.hasValue()) return undefined
    const q = this.instance.value()
    const json = Object.keys(q.surveyJsonSnapshot ?? {}).length
      ? q.surveyJsonSnapshot
      : q.formType?.formJson
    return json ? { ...json, questionsOnPageMode: 'singlePage' } : undefined
  })

  // By template reference, so page specs can swap in a stub renderer.
  private readonly renderer = viewChild<SurveyRenderer>('renderer')

  constructor() {
    // After render, because the renderer only exists once the form has loaded.
    afterRenderEffect(() => {
      this.renderer()?.restore({ data: this.answers(), pageNo: 0 })
    })
  }
}
