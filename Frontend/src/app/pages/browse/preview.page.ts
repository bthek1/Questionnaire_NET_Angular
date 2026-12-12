import { Component, computed, inject, input } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { Router, RouterLink } from '@angular/router'
import { FormsService } from '@/api/forms.service'
import { CreatedInstances } from '@/lib/created-instances'
import { mutation } from '@/lib/mutation'
import { SurveyRenderer } from '@/survey/survey-renderer'
import { ButtonDirective } from '@/ui/button'
import { RecordingNotice } from '@/ui/recording-notice'
import { Skeleton } from '@/ui/skeleton'

/** A public form before a visitor starts it: every page at once, read-only. */
@Component({
  imports: [RouterLink, ButtonDirective, RecordingNotice, Skeleton, SurveyRenderer],
  template: `
    @if (form.isLoading() && !form.hasValue()) {
      <app-skeleton />
    } @else if (!form.hasValue()) {
      <div class="flex min-h-[40vh] flex-col items-center justify-center gap-4">
        <p class="font-medium text-red-600">Form not found.</p>
        <p class="text-sm text-[var(--color-muted-foreground)]">
          It may have been removed or made private.
        </p>
        <a appButton variant="outline" routerLink="/forms">See all forms</a>
      </div>
    } @else {
      @let f = form.value();
      <div class="space-y-6">
        <a appButton size="sm" variant="outline" routerLink="/forms">← Forms</a>
        <div class="flex flex-wrap items-start justify-between gap-4">
          <div class="min-w-0 space-y-1">
            <h1 class="break-words text-2xl font-semibold">{{ f.formType.title }}</h1>
            @if (f.name) {
              <p class="break-words text-[var(--color-muted-foreground)]">{{ f.name }}</p>
            }
          </div>
          <button appButton type="button" [disabled]="start.pending()" (click)="onStart()">
            {{ start.pending() ? 'Starting…' : 'Start' }}
          </button>
        </div>
        @if (start.error(); as error) {
          <p role="alert" class="text-sm text-red-600">{{ error.message }}</p>
        }
        <p
          class="rounded-lg border border-dashed px-4 py-2 text-sm text-[var(--color-muted-foreground)]"
        >
          This is a preview. Press Start to fill in your own copy.
        </p>
        <app-recording-notice />
        <app-survey-renderer [surveyJson]="json()!" [readOnly]="true" />
      </div>
    }
  `,
})
export class BrowsePreviewPage {
  readonly id = input.required<string>()
  private api = inject(FormsService)
  private router = inject(Router)
  private created = inject(CreatedInstances)

  protected readonly form = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  })

  // Read-only mode hides the page buttons, so every page is shown at once.
  protected readonly json = computed(() =>
    this.form.hasValue()
      ? { ...this.form.value().formType.formJson, questionsOnPageMode: 'singlePage' }
      : undefined,
  )

  protected readonly start = mutation((id: string) => this.api.start(id))

  protected async onStart() {
    const response = await this.start.run(this.id()).catch(() => null)
    if (!response) return
    this.created.add(response)
    await this.router.navigate(['/take', response.shareToken])
  }
}
