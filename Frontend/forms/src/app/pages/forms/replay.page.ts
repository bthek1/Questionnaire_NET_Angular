import {
  Component,
  afterRenderEffect,
  computed,
  effect,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { FormsService } from '@/api/forms.service'
import { localDateTime } from '@/lib/format'
import { browserCodes, fold, formHash } from '@/lib/respondent-commands'
import { historyUsers } from '@/lib/history-users'
import { FORM_STATUS_LABEL, formStatus } from '@/lib/form-status'
import { EditHistoryPanel } from '@/survey/edit-history-panel'
import { SurveyRenderer } from '@/survey/survey-renderer'
import { ButtonDirective } from '@shared/ui/button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'

/** Playback waits the real time between events, but never more than this. */
export const MAX_GAP_MS = 2000
export const SPEEDS = [1, 4, 16] as const

/** The owner replays a response: the survey as it was after each recorded event. */
@Component({
  imports: [RouterLink, ButtonDirective, Skeleton, StatusBadge, SurveyRenderer, EditHistoryPanel],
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
          <a appButton size="sm" variant="outline" [routerLink]="['/forms', id(), 'results']">
            Back to results
          </a>
          <h1 class="text-2xl font-semibold">
            Replay: {{ q.formType?.title ?? 'Form' }}{{ q.name ? ' - ' + q.name : '' }}
          </h1>
          <app-status-badge [status]="formStatus(q)">{{
            statusLabel[formStatus(q)]
          }}</app-status-badge>
        </div>

        @if (log.isLoading() && !log.hasValue()) {
          <app-skeleton />
        } @else if (!log.hasValue()) {
          <p class="text-red-600">The recorded interactions could not be loaded.</p>
        } @else if (events().length === 0) {
          <div
            class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
          >
            <p>No recorded interactions for this form yet.</p>
            <p class="mt-1 text-sm">Responses started before history was added have none.</p>
          </div>
        } @else {
          @if (formChanged()) {
            <p
              data-testid="replay-form-changed"
              class="rounded-lg border border-amber-300 bg-amber-50 px-4 py-2 text-sm text-amber-900"
            >
              The form changed after the respondent started, so the replay may not match what they
              saw.
            </p>
          }
          <div
            role="group"
            aria-label="Playback"
            class="flex flex-wrap items-center gap-2 rounded-lg border bg-[var(--color-card)] p-3"
          >
            <button appButton size="sm" variant="outline" type="button" (click)="seek(0)">
              Start
            </button>
            <button
              appButton
              size="sm"
              variant="outline"
              type="button"
              [disabled]="index() === 0"
              (click)="seek(index() - 1)"
            >
              Back
            </button>
            <button appButton size="sm" type="button" class="w-20" (click)="togglePlay()">
              {{ playing() ? 'Pause' : 'Play' }}
            </button>
            <button
              appButton
              size="sm"
              variant="outline"
              type="button"
              [disabled]="index() === last()"
              (click)="seek(index() + 1)"
            >
              Forward
            </button>
            <button appButton size="sm" variant="outline" type="button" (click)="seek(last())">
              End
            </button>
            <div class="flex items-center gap-1" role="group" aria-label="Speed">
              @for (s of speeds; track s) {
                <button
                  appButton
                  size="sm"
                  [variant]="speed() === s ? 'secondary' : 'ghost'"
                  type="button"
                  [attr.aria-pressed]="speed() === s"
                  (click)="speed.set(s)"
                >
                  {{ s }}x
                </button>
              }
            </div>
            <div class="flex min-w-48 flex-1 items-center gap-3">
              <input
                type="range"
                aria-label="Event"
                class="min-w-16 flex-1 accent-[var(--color-primary)]"
                min="0"
                [max]="last()"
                [value]="index()"
                (input)="seek(+$any($event.target).value)"
              />
              <span
                data-testid="replay-position"
                class="text-xs whitespace-nowrap text-[var(--color-muted-foreground)] tabular-nums"
              >
                #{{ current()?.seq }} of {{ events().length - 1 }},
                {{ localDateTime(current()?.at ?? '') }}
              </span>
            </div>
            <p
              data-testid="replay-browser"
              class="w-full text-xs text-[var(--color-muted-foreground)]"
            >
              @if (browsers().length > 1) {
                {{ browsers().length }} browsers sent these events. This one:
              } @else {
                Browser:
              }
              <span class="font-medium tabular-nums"
                >{{ currentUser() }}{{ current()?.visitor ?? 'Not recorded' }}</span
              >
            </p>
          </div>

          <div class="lg:grid lg:grid-cols-[minmax(0,1fr)_18rem] lg:items-start lg:gap-6">
            <div class="min-w-0">
              @if (json(); as json) {
                <app-survey-renderer #renderer [surveyJson]="json" [readOnly]="true" />
              }
            </div>
            <aside
              data-testid="history-panel"
              class="mt-4 rounded-lg border bg-[var(--color-card)] lg:sticky lg:top-4 lg:mt-0"
            >
              <app-edit-history-panel
                [events]="events()"
                [current]="current()?.seq"
                (jump)="seekSeq($event)"
              />
            </aside>
          </div>
        }
      </div>
    }
  `,
})
export class ReplayPage {
  readonly id = input.required<string>()
  private api = inject(FormsService)
  protected readonly localDateTime = localDateTime
  protected readonly formStatus = formStatus
  protected readonly statusLabel = FORM_STATUS_LABEL
  protected readonly speeds = SPEEDS

  protected readonly instance = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  })
  protected readonly log = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.listCommandsForForm(params),
  })
  protected readonly events = computed(() => (this.log.hasValue() ? this.log.value() : []))
  protected readonly browsers = computed(() => browserCodes(this.events()))
  private readonly users = computed(() => historyUsers(this.events()))
  /** The name the history panel gives the current browser, when there are several. */
  protected readonly currentUser = computed(() => {
    const e = this.current()
    return this.browsers().length > 1 && e?.visitor ? `${this.users().get(e.seq)!.label}, ` : ''
  })
  private readonly steps = computed(() => fold(this.events()))
  protected readonly last = computed(() => Math.max(this.events().length - 1, 0))

  protected readonly index = signal(0)
  protected readonly playing = signal(false)
  protected readonly speed = signal<number>(1)
  protected readonly current = computed(() => this.events()[this.index()])

  // The definition the respondent submitted against; before submit, the live one.
  protected readonly json = computed(() => {
    if (!this.instance.hasValue()) return undefined
    const q = this.instance.value()
    return Object.keys(q.surveyJsonSnapshot ?? {}).length
      ? q.surveyJsonSnapshot
      : q.formType?.formJson
  })
  protected readonly formChanged = computed(() => {
    const started = this.events().find((e) => e.command === 'StartForm')
    const json = this.json()
    return !!started && !!json && started.payload.formHash !== formHash(json)
  })

  // By template reference, so page specs can swap in a stub renderer.
  private readonly renderer = viewChild<SurveyRenderer>('renderer')

  constructor() {
    // After render, because the renderer only exists once both resources have loaded.
    afterRenderEffect(() => {
      const renderer = this.renderer()
      const step = this.steps()[this.index()]
      if (!renderer || !step) return
      renderer.restore(step)
      const event = this.current()
      if (event?.command === 'ChangeAnswer' && !event.payload.derived)
        renderer.reveal(event.payload.name)
    })

    effect((onCleanup) => {
      if (!this.playing()) return
      const i = this.index()
      if (i >= this.last()) {
        this.playing.set(false)
        return
      }
      const timer = setTimeout(() => this.index.set(i + 1), this.delay(i))
      onCleanup(() => clearTimeout(timer))
    })
  }

  protected seek(index: number) {
    this.index.set(Math.min(Math.max(index, 0), this.last()))
  }

  protected seekSeq(seq: number) {
    const index = this.events().findIndex((e) => e.seq === seq)
    if (index >= 0) this.seek(index)
  }

  protected togglePlay() {
    if (!this.playing() && this.index() === this.last()) this.index.set(0)
    this.playing.update((p) => !p)
  }

  private delay(i: number): number {
    const events = this.events()
    const gap = Date.parse(events[i + 1].at) - Date.parse(events[i].at)
    return Math.min(Math.max(gap, 0) || 0, MAX_GAP_MS) / this.speed()
  }
}
