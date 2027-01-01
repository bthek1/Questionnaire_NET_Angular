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
import { HttpErrorResponse } from '@angular/common/http'
import { rxResource } from '@angular/core/rxjs-interop'
import { firstValueFrom, forkJoin, map, of } from 'rxjs'
import { PublicService, type ShareLink } from '@/api/public.service'
import { CommandBuffer } from '@/lib/command-buffer'
import { SURVEY_TRANSPORT } from '@/lib/survey-transport'
import { mergeCommands } from '@/lib/merge-commands'
import { historyPath } from '@/lib/history-graph'
import {
  diffAnswers,
  fold,
  formHash,
  formatValue,
  nextCommand,
  type RespondentCommand,
  type CommandName,
  type PayloadOf,
  type Step,
} from '@/lib/respondent-commands'
import { asError } from '@shared/api/http'
import { ButtonDirective } from '@shared/ui/button'
import { RecordingNotice } from '@/ui/recording-notice'
import { EditHistoryPanel } from './edit-history-panel'
import type { Form } from '@/types'
import { SurveyRenderer, type ValueChange } from './survey-renderer'

/** Sends this long after the last change, and at most this long after the first unsent one. */
const SEND_MS = { quiet: 300, max: 1000 }
/** After a failed send or load. */
const RETRY_MS = 3000
/** Loads even without a signal, in case one was lost or the stream is down. */
const FALLBACK_MS = 30_000
/** A jump plays at most this many frames, each shown for this long. */
const MAX_FRAMES = 25
const FRAME_MS = { min: 40, max: 150, total: 1000 }

/**
 * A survey with its interaction log: every answer, page change and jump becomes an event,
 * and the side panel lists them. A click on a row shows the survey at that point; the jump
 * is logged only when the respondent changes something from there.
 * With a share token the log is stored, and a reload resumes from it. Other people may fill in
 * the same form: their events are pulled into the log and their answers into the survey.
 */

/** An earlier point on screen. Nothing is logged until the respondent changes something. */
interface Viewing {
  seq: number
  step: Step
  /** What SurveyJS recomputed when the step was restored. */
  derived: { name: string; value?: unknown }[]
  /** The page shown now; the respondent may move between pages while looking. */
  pageNo: number
}

/** A frame of the rewind or fast-forward that plays before a jump lands. */
interface Travel {
  /** The event whose state is on screen. */
  seq: number
  back: boolean
  /** Where the jump lands; undefined for the latest point. */
  to?: number
}

@Component({
  selector: 'app-recorded-survey',
  imports: [SurveyRenderer, EditHistoryPanel, ButtonDirective, RecordingNotice],
  template: `
    <app-recording-notice class="mb-4" />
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
        @if (travel(); as t) {
          <div
            data-testid="history-travel"
            class="mb-3 flex items-center gap-2 rounded-lg border bg-[var(--color-muted)] px-3 py-2 text-sm"
          >
            <svg
              aria-hidden="true"
              viewBox="0 0 16 16"
              [class]="'size-4 fill-[var(--color-primary)]' + (t.back ? ' -scale-x-100' : '')"
            >
              <path d="M1 3l7 5-7 5zM8 3l7 5-7 5z" />
            </svg>
            <span
              >{{ t.back ? 'Rewinding' : 'Fast-forwarding' }}
              {{ t.to === undefined ? 'to the latest' : 'to #' + t.to }}, at #{{ t.seq }}</span
            >
          </div>
        } @else if (viewing(); as v) {
          <div
            data-testid="history-viewing"
            class="mb-3 flex flex-wrap items-center justify-between gap-2 rounded-lg border bg-[var(--color-muted)] px-3 py-2 text-sm"
          >
            <span
              >Viewing #{{ v.seq }}{{ viewingLabel() }}. Change an answer to continue from
              here.</span
            >
            <button type="button" appButton variant="outline" size="sm" (click)="showLatest()">
              Back to latest
            </button>
          </div>
        }
        @if (refused(); as reason) {
          <p
            role="alert"
            data-testid="answers-refused"
            class="mb-3 rounded-lg border border-red-600 px-3 py-2 text-sm text-red-600"
          >
            Your latest answers are not saved yet: {{ reason }} Do not close this page before you
            press Complete, which sends all your answers.
          </p>
        }
        <!-- The stored log must be in place before the model reports ready. -->
        @if (stored.isLoading()) {
          <p class="py-8 text-center text-sm text-[var(--color-muted-foreground)]">
            Loading your answers...
          </p>
        } @else {
          <!-- inert while a jump plays: an answer given mid-way would land on a passing frame. -->
          <app-survey-renderer
            #renderer
            [attr.inert]="travel() ? '' : null"
            [class]="travel() ? 'block opacity-80 transition-opacity' : 'block transition-opacity'"
            [surveyJson]="surveyJson()"
            [priorAnswers]="priorAnswers()"
            (ready)="onReady($event)"
            (valueChanged)="onValueChanged($event)"
            (pageChanged)="onPageChanged($event)"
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
        <app-edit-history-panel
          [events]="events()"
          [current]="travel()?.seq ?? viewing()?.seq"
          (jump)="jumpTo($event)"
        />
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
  readonly link = input<ShareLink | undefined>(undefined)
  /** The answers, after a `CompleteForm` event is recorded and the log is sent. */
  /** The first question can be answered. */
  readonly ready = output<void>()
  readonly complete = output<object>()
  /** Someone else submitted the form while it was open here. */
  readonly submittedElsewhere = output<Form>()

  private readonly api = inject(PublicService)
  private readonly transport = inject(SURVEY_TRANSPORT)
  protected readonly stored = rxResource({
    params: () => this.link(),
    stream: ({ params }) =>
      params
        ? forkJoin([this.api.listCommands(params), this.transport.unsent.load(params)]).pipe(
            // As after a pull: others may have added to the log since these were recorded.
            map(([stored, unsent]) => mergeCommands(unsent, -1, stored)),
          )
        : of(mergeCommands([], -1, [])),
  })
  // A failed load leaves the stored seqs unknown; sending new ones could collide with them.
  // Set in onReady, not computed: the resource is torn down before the destroy hook records
  // `CloseForm`, and a computed would then read false.
  private persist = false
  private readonly buffer = new CommandBuffer({
    send: async (events) => {
      // The server would refuse the same batch again, and it can hold megabytes.
      if (this.refused()) throw new Error(this.refused())
      try {
        await firstValueFrom(this.api.appendCommands(this.link()!, events))
      } catch (e) {
        const cause = (e as Error).cause ?? e
        if (cause instanceof HttpErrorResponse && [400, 413].includes(cause.status))
          this.refused.set(asError(e).message)
        throw e
      }
      this.storedThrough = events.at(-1)!.seq
      this.keep()
    },
    pull: () => this.pull(),
    beacon: (events) =>
      this.transport.beacon(this.api.commandsUrl(this.link()!), { commands: events }),
  })

  /** Why the server refuses the queue for good, unlike a lost connection or a taken seq. */
  protected readonly refused = signal('')
  /** The highest seq this page knows to be stored; a pull asks for what comes after it. */
  private storedThrough = -1
  /** How often someone else's events joined the log. */
  private merges = 0
  private syncing = false
  /** A sync was asked for while one was running. */
  private syncAgain = false
  /** The highest seq the server said it has; Infinity when only a load can tell. */
  private latestSeq = -1
  private submittedSignal = false
  private finished = false
  private sendTimer: ReturnType<typeof setTimeout> | undefined = undefined
  private unsentSince: number | undefined = undefined
  private readonly stream = this.transport.stream(({ seq, submitted }) => {
    this.latestSeq = Math.max(this.latestSeq, seq ?? Infinity)
    this.submittedSignal ||= submitted
    void this.sync(false)
  })

  // By template reference, so page specs can swap in a stub renderer.
  private readonly renderer = viewChild.required<SurveyRenderer>('renderer')
  protected readonly events = signal<RespondentCommand[]>([])
  private readonly steps = computed(() => fold(this.events()))
  protected readonly edits = computed(
    () => this.events().filter((e) => e.command === 'ChangeAnswer' && !e.payload.derived).length,
  )
  protected readonly historyOpen = signal(false)
  protected readonly viewing = signal<Viewing | undefined>(undefined)
  protected readonly travel = signal<Travel | undefined>(undefined)
  private travelTimer: ReturnType<typeof setTimeout> | undefined = undefined
  /** What the viewed point did, since the graph points carry no text. */
  protected readonly viewingLabel = computed(() => {
    const seq = this.viewing()?.seq
    const e = this.events().find((e) => e.seq === seq)
    if (e?.command === 'ChangeAnswer') {
      return ` (${e.payload.title || e.payload.name}: ${formatValue(e.payload.value)})`
    }
    if (e?.command === 'ChangePage') return ` (Page ${e.payload.pageNo + 1})`
    return e?.command === 'StartForm' ? ' (Start)' : ''
  })
  // True between this page load's first or `OpenForm` event and its `CloseForm` or `CompleteForm`.
  private isOpen = false

  /** The log so far, for callers that store or check it. */
  readonly log = this.events.asReadonly()

  constructor() {
    const { page } = this.transport
    const refresh = () => {
      if (!page.hidden) this.listen()
      void this.sync()
    }
    const timer = setInterval(refresh, FALLBACK_MS)
    const unwatch = page.watch({
      shown: refresh,
      // A hidden page needs no news, and a browser allows only a few connections per site.
      hidden: () => {
        this.buffer.beacon()
        this.stream.close()
      },
      // Beacon at once: the page may be gone before the next flush.
      closed: () => {
        this.close()
        this.buffer.beacon()
        this.stream.close()
      },
      // A new open with the same log.
      reopened: () => {
        this.open()
        refresh()
      },
    })
    inject(DestroyRef).onDestroy(() => {
      clearInterval(timer)
      clearTimeout(this.travelTimer)
      unwatch()
      this.close()
      clearTimeout(this.sendTimer)
      this.buffer.beacon()
      this.stream.close()
    })
  }

  private listen() {
    if (this.persist && !this.finished) this.stream.open(this.api.streamUrl(this.link()!))
  }

  private finish() {
    this.finished = true
    // The server refuses events after submit, so a completed log is never closed.
    this.isOpen = false
    clearTimeout(this.sendTimer)
    this.stream.close()
  }

  record<T extends CommandName>(command: T, payload: PayloadOf<T>) {
    const viewing = this.viewing()
    if (viewing && (command === 'ChangeAnswer' || command === 'CompleteForm'))
      this.continueFrom(viewing)
    const event = nextCommand(this.events(), command, payload)
    this.events.update((events) => [...events, event])
    if (!this.persist) return
    this.buffer.push(event)
    this.keep([event])
    this.unsentSince ??= Date.now()
    this.syncIn(Math.min(SEND_MS.quiet, this.unsentSince + SEND_MS.max - Date.now()))
  }

  /** Saves what is unsent where it outlives this page, when there is such a place. */
  private keep(commands: RespondentCommand[] = [], replace = false) {
    this.transport.unsent.save(this.link()!, { through: this.storedThrough, commands, replace })
  }

  private syncIn(ms: number) {
    clearTimeout(this.sendTimer)
    if (!this.finished) this.sendTimer = setTimeout(() => void this.sync(false), Math.max(0, ms))
  }

  /** Sends the queued events. Resolves true when none are left. */
  flush(): Promise<boolean> {
    return this.persist ? this.buffer.flush() : Promise.resolve(true)
  }

  /**
   * Sends what is queued, then loads what others changed: always, or with `load` false only
   * when the server said that there is something new.
   */
  private async sync(load = true) {
    if (!this.persist || this.finished) return
    if (load) this.latestSeq = Infinity
    this.syncAgain = true
    if (this.syncing) return
    this.syncing = true
    let sent = true
    try {
      while (this.syncAgain && !this.finished) {
        this.syncAgain = false
        this.unsentSince = undefined
        sent = await this.buffer.flush()
        // After the send: the signal for this page's own events asks for nothing new.
        if (this.isBehind()) await this.buffer.pull()
        // Another page's `CompleteForm` arrives just before its submit; a refused send can come
        // after it. `finished` is set when this page completed the form.
        const completed = this.events().at(-1)?.command === 'CompleteForm'
        if ((!sent || completed || this.submittedSignal) && !this.finished) {
          await this.checkSubmitted()
        }
      }
    } finally {
      this.syncing = false
    }
    if ((!sent && !this.refused()) || this.isBehind() || this.submittedSignal) this.syncIn(RETRY_MS)
  }

  private isBehind() {
    return !this.transport.page.hidden && this.latestSeq > this.storedThrough
  }

  private async checkSubmitted() {
    const form = await firstValueFrom(this.api.getForm(this.link()!)).catch(() => null)
    if (!form?.submittedAt || this.finished) return
    this.finish()
    this.submittedElsewhere.emit(form)
  }

  private async pull(): Promise<boolean> {
    // The frames of a jump hold positions in the log. It lasts a second at most.
    if (this.travel()) return false
    // Cleared first, so that what the server says during the load stays, and asks for another one.
    const asked = this.latestSeq
    this.latestSeq = -1
    const incoming = await firstValueFrom(
      this.api.listCommands(this.link()!, this.storedThrough),
    ).catch(() => undefined)
    if (!incoming || this.travel()) {
      this.latestSeq = Math.max(this.latestSeq, asked)
      return false
    }
    if (!incoming.length) return false
    const before = this.steps().at(-1)!.data
    const merged = mergeCommands(this.events(), this.storedThrough, incoming)
    this.storedThrough = merged.storedThrough
    this.buffer.replace(merged.pending)
    this.keep(merged.pending, true)
    this.events.set(merged.events)
    if (!merged.changed) return true

    this.merges++
    const viewing = this.viewing()
    // An older point stays on screen; "Back to latest" then shows the new answers.
    if (viewing) this.viewing.set({ ...viewing, seq: merged.seqs.get(viewing.seq) ?? viewing.seq })
    else if (!this.finished) this.renderer().merge(diffAnswers(before, this.steps().at(-1)!.data))
    return true
  }

  protected onReady(step: Step) {
    this.stopTravel()
    this.ready.emit()
    this.persist = !!this.link() && this.stored.hasValue()
    // A reload: continue the stored log instead of starting a new one.
    if (this.events().length === 0 && this.stored.hasValue()) {
      const { events, pending, storedThrough } = this.stored.value()
      this.events.set(events)
      this.storedThrough = storedThrough
      if (pending.length) {
        this.buffer.replace(pending)
        this.keep(pending, true)
        this.syncIn(SEND_MS.quiet)
      }
    }
    if (this.events().length === 0) {
      this.record('StartForm', { ...step, formHash: formHash(this.surveyJson()) })
      this.isOpen = true
    } else {
      this.open()
      this.viewing.set(undefined)
      // The model was rebuilt under an existing log: put the respondent back where they were.
      this.restoreTo(this.steps().at(-1)!)
    }
    if (!this.transport.page.hidden) this.listen()
  }

  protected onValueChanged(change: ValueChange) {
    const { name, value, title, derived } = change
    this.record('ChangeAnswer', { name, value, title, ...(derived ? { derived } : {}) })
  }

  protected onPageChanged(pageNo: number) {
    const viewing = this.viewing()
    if (viewing) this.viewing.set({ ...viewing, pageNo })
    else this.record('ChangePage', { pageNo })
  }

  /** Shows the state after event `seq`. Logs nothing until the respondent changes something. */
  protected jumpTo(seq: number) {
    const events = this.events()
    const index = events.findIndex((e) => e.seq === seq)
    if (index < 0) return
    this.historyOpen.set(false)
    // Later events that leave the state as it is make this row the latest point.
    const latest = events
      .slice(index + 1)
      .every(
        (e) =>
          e.command === 'OpenForm' ||
          e.command === 'CloseForm' ||
          (e.command === 'ChangeAnswer' && !!e.payload.derived),
      )
    if (latest) return this.showLatest()
    this.travelTo(index, seq, () => {
      const step = this.steps()[index]
      const actual = this.renderer().restore(step)
      this.viewing.set({
        seq,
        step,
        derived: diffAnswers(step.data, actual.data),
        pageNo: actual.pageNo,
      })
    })
  }

  protected showLatest() {
    if (!this.viewing() && !this.travel()) return
    this.travelTo(this.events().length - 1, undefined, () => {
      this.viewing.set(undefined)
      this.restoreTo(this.steps().at(-1)!)
    })
  }

  /**
   * Plays the answers changed between the point on screen and event `index`, backwards or
   * forwards along the graph, then calls `land`. A new jump during play starts from the frame
   * on screen. With reduced motion, or no `matchMedia` (jsdom), it lands at once.
   */
  private travelTo(index: number, to: number | undefined, land: () => void) {
    const shownSeq = this.travel()?.seq ?? this.viewing()?.seq
    this.stopTravel()
    const events = this.events()
    const from =
      shownSeq === undefined ? events.length - 1 : events.findIndex((e) => e.seq === shownSeq)
    const animate = window.matchMedia?.('(prefers-reduced-motion: no-preference)').matches ?? false
    // Only answers and page moves change what is on screen.
    let frames = animate
      ? historyPath(events, from, index).filter(({ index: i }) => {
          const e = events[i]
          return e.command === 'ChangePage' || (e.command === 'ChangeAnswer' && !e.payload.derived)
        })
      : []
    const stride = Math.ceil(frames.length / MAX_FRAMES)
    frames = frames.filter((_, i) => (frames.length - 1 - i) % stride === 0)
    const ms = Math.min(FRAME_MS.max, Math.max(FRAME_MS.min, FRAME_MS.total / frames.length))
    const tick = (i: number) => {
      if (i === frames.length) {
        this.stopTravel()
        land()
        // Others may have changed something while the jump played.
        if (this.isBehind()) void this.sync(false)
        return
      }
      const { index: at, back } = frames[i]
      this.renderer().restore(this.steps()[at])
      this.travel.set({ seq: events[at].seq, back, to })
      this.travelTimer = setTimeout(() => tick(i + 1), ms)
    }
    tick(0)
  }

  private stopTravel() {
    clearTimeout(this.travelTimer)
    this.travelTimer = undefined
    this.travel.set(undefined)
  }

  /** The respondent changed something while looking back: the jump becomes part of the log. */
  private continueFrom(viewing: Viewing) {
    this.viewing.set(undefined)
    this.record('JumpTo', { toSeq: viewing.seq })
    for (const change of viewing.derived) this.record('ChangeAnswer', { ...change, derived: true })
    if (viewing.pageNo !== viewing.step.pageNo) {
      this.record('ChangePage', { pageNo: viewing.pageNo })
    }
  }

  private open() {
    if (this.isOpen || this.events().at(-1)?.command === 'CompleteForm') return
    this.record('OpenForm', {})
    this.isOpen = true
  }

  private close() {
    if (!this.isOpen) return
    this.isOpen = false
    this.record('CloseForm', {})
  }

  private restoreTo(step: Step) {
    const actual = this.renderer().restore(step)
    for (const change of diffAnswers(step.data, actual.data)) {
      this.record('ChangeAnswer', { ...change, derived: true })
    }
  }

  protected async onComplete(data: object) {
    const viewing = this.viewing()
    if (viewing) this.continueFrom(viewing)
    // Expressions recompute from everyone's answers, which no single log entry recorded. Logged
    // here only: on each merge, two open pages could answer each other for ever.
    if (this.merges) {
      for (const change of diffAnswers(this.steps().at(-1)!.data, data as Step['data'])) {
        this.record('ChangeAnswer', { ...change, derived: true })
      }
    }
    this.record('CompleteForm', {})
    this.finish()
    // Send the log before the answers, so the server can compare the two at submit.
    const merges = this.merges
    await this.flush()
    // Someone else's last change arrived with that flush: submit it too.
    this.complete.emit(this.merges > merges ? this.steps().at(-1)!.data : data)
  }
}
