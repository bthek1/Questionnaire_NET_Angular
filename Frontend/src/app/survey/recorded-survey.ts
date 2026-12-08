import {
  Component,
  DestroyRef,
  computed,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { firstValueFrom, of } from 'rxjs'
import { FormsService } from '@/api/forms.service'
import { EventBuffer } from '@/lib/event-buffer'
import {
  diffAnswers,
  fold,
  formHash,
  nextEvent,
  type FormEvent,
  type FormEventType,
  type PayloadOf,
  type Step,
} from '@/lib/form-events'
import { ButtonDirective } from '@/ui/button'
import { EditHistoryPanel } from './edit-history-panel'
import { SurveyRenderer, type ValueChange } from './survey-renderer'

const FLUSH_MS = 3000

/**
 * A survey with its interaction log: every answer, page change and jump becomes an event,
 * the side panel lists them, and a click on a row moves the survey back to that point.
 * With a share token the log is stored, and a reload resumes from it.
 */
@Component({
  selector: 'app-recorded-survey',
  imports: [SurveyRenderer, EditHistoryPanel, ButtonDirective],
  template: `
    <!-- On a phone the panel is a drawer; a floating button would cover the survey's own buttons. -->
    <div class="mb-3 flex justify-end lg:hidden">
      <button
        type="button"
        appButton
        variant="outline"
        size="sm"
        [attr.aria-expanded]="historyOpen()"
        (click)="historyOpen.set(true)"
      >
        History ({{ edits() }})
      </button>
    </div>
    <div class="lg:grid lg:grid-cols-[minmax(0,1fr)_18rem] lg:items-start lg:gap-6">
      <div class="min-w-0">
        <!-- The stored log must be in place before the model reports ready. -->
        @if (stored.isLoading()) {
          <p class="py-8 text-center text-sm text-[var(--color-muted-foreground)]">
            Loading your answers...
          </p>
        } @else {
          <app-survey-renderer
            #renderer
            [surveyJson]="surveyJson()"
            [priorAnswers]="priorAnswers()"
            (ready)="onReady($event)"
            (valueChanged)="onValueChanged($event)"
            (pageChanged)="record('page_changed', { pageNo: $event })"
            (complete)="onComplete($event)"
          />
        }
      </div>
      <aside
        data-testid="history-panel"
        [class]="
          historyOpen()
            ? 'fixed inset-x-0 bottom-0 z-40 max-h-[70vh] overflow-hidden rounded-t-lg border bg-[var(--color-card)] shadow-lg lg:sticky lg:top-4 lg:z-auto lg:max-h-none lg:rounded-lg lg:shadow-none'
            : 'hidden rounded-lg border bg-[var(--color-card)] lg:sticky lg:top-4 lg:block'
        "
      >
        <app-edit-history-panel [events]="events()" (jump)="jumpTo($event)" />
        <button
          type="button"
          class="w-full border-t px-3 py-2 text-sm text-[var(--color-primary)] lg:hidden"
          (click)="historyOpen.set(false)"
        >
          Close
        </button>
      </aside>
    </div>
  `,
})
export class RecordedSurvey {
  readonly surveyJson = input.required<object>()
  readonly priorAnswers = input<Record<string, unknown> | undefined>(undefined)
  /** Stores the log under this form and resumes from it. Without one the log stays local. */
  readonly shareToken = input<string | undefined>(undefined)
  /** The answers, after a `completed` event is recorded and the log is sent. */
  readonly complete = output<object>()

  private readonly api = inject(FormsService)
  protected readonly stored = rxResource({
    params: () => this.shareToken(),
    stream: ({ params }) => (params ? this.api.listEvents(params) : of([])),
  })
  // A failed load leaves the stored seqs unknown; sending new ones could collide with them.
  // Set in onReady, not computed: the resource is torn down before the destroy hook records
  // `closed`, and a computed would then read false.
  private persist = false
  private readonly buffer = new EventBuffer({
    send: (events) => firstValueFrom(this.api.appendEvents(this.shareToken()!, events)),
    beacon: (events) =>
      void fetch(this.api.eventsUrl(this.shareToken()!), {
        method: 'POST',
        keepalive: true,
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ events }),
      }).catch(() => undefined),
  })

  // By template reference, so page specs can swap in a stub renderer.
  private readonly renderer = viewChild.required<SurveyRenderer>('renderer')
  protected readonly events = signal<FormEvent[]>([])
  private readonly steps = computed(() => fold(this.events()))
  protected readonly edits = computed(
    () => this.events().filter((e) => e.type === 'value_changed' && !e.payload.derived).length,
  )
  protected readonly historyOpen = signal(false)
  // True between this page load's first or `opened` event and its `closed` or `completed`.
  private isOpen = false

  /** The log so far, for callers that store or check it. */
  readonly log = this.events.asReadonly()

  constructor() {
    const timer = setInterval(() => void this.flush(), FLUSH_MS)
    const onHide = () => {
      if (document.visibilityState === 'hidden') this.buffer.beacon()
    }
    // pagehide, not visibilitychange: switching tabs hides the page but does not close it.
    // Beacon at once: the page may be gone before the next flush.
    const onPageHide = () => {
      this.close()
      this.buffer.beacon()
    }
    // A page restored from the back/forward cache is a new open with the same log.
    const onPageShow = (e: PageTransitionEvent) => {
      if (e.persisted) this.open()
    }
    document.addEventListener('visibilitychange', onHide)
    window.addEventListener('pagehide', onPageHide)
    window.addEventListener('pageshow', onPageShow)
    inject(DestroyRef).onDestroy(() => {
      clearInterval(timer)
      document.removeEventListener('visibilitychange', onHide)
      window.removeEventListener('pagehide', onPageHide)
      window.removeEventListener('pageshow', onPageShow)
      this.close()
      this.buffer.beacon()
    })
  }

  record<T extends FormEventType>(type: T, payload: PayloadOf<T>) {
    const event = nextEvent(this.events(), type, payload)
    this.events.update((events) => [...events, event])
    if (this.persist) this.buffer.push(event)
  }

  /** Sends the queued events. Resolves true when none are left. */
  flush(): Promise<boolean> {
    return this.persist ? this.buffer.flush() : Promise.resolve(true)
  }

  protected onReady(step: Step) {
    this.persist = !!this.shareToken() && this.stored.hasValue()
    // A reload: continue the stored log instead of starting a new one.
    if (this.events().length === 0 && this.stored.hasValue()) this.events.set(this.stored.value())
    if (this.events().length === 0) {
      this.record('started', { ...step, formHash: formHash(this.surveyJson()) })
      this.isOpen = true
    } else {
      this.open()
      // The model was rebuilt under an existing log: put the respondent back where they were.
      this.restoreTo(this.steps().at(-1)!)
    }
  }

  protected onValueChanged(change: ValueChange) {
    const { name, value, title, derived } = change
    this.record('value_changed', { name, value, title, ...(derived ? { derived } : {}) })
  }

  protected jumpTo(seq: number) {
    const index = this.events().findIndex((e) => e.seq === seq)
    if (index < 0) return
    const step = this.steps()[index]
    this.record('jumped', { toSeq: seq })
    this.restoreTo(step)
    this.historyOpen.set(false)
  }

  private open() {
    if (this.isOpen || this.events().at(-1)?.type === 'completed') return
    this.record('opened', {})
    this.isOpen = true
  }

  private close() {
    if (!this.isOpen) return
    this.isOpen = false
    this.record('closed', {})
  }

  private restoreTo(step: Step) {
    const actual = this.renderer().restore(step)
    for (const change of diffAnswers(step.data, actual.data)) {
      this.record('value_changed', { ...change, derived: true })
    }
  }

  protected async onComplete(data: object) {
    this.record('completed', {})
    // The server refuses events after submit, so a completed log is never closed.
    this.isOpen = false
    // Send the log before the answers, so the server can compare the two at submit.
    await this.flush()
    this.complete.emit(data)
  }
}
