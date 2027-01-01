import { Component, computed, effect, inject, input, signal } from '@angular/core'
import { HttpErrorResponse } from '@angular/common/http'
import { rxResource } from '@angular/core/rxjs-interop'
import { firstValueFrom } from 'rxjs'
import { PublicService, type ShareLink } from '@/api/public.service'
import { evaluateMetrics } from '@/lib/metrics'
import { RecordedSurvey } from '@/survey/recorded-survey'
import { mutation } from '@shared/lib/mutation'
import { NativeChannel, type SubmitState } from './native'

/** An answer of the server, as it comes or, with the web's interceptor, as the cause of an error. */
export function isRefusal(error: Error | undefined) {
  const answer = error instanceof HttpErrorResponse ? error : error?.cause
  return answer instanceof HttpErrorResponse && answer.status >= 400 && answer.status < 500
}

/**
 * The web's take page (pages/take) in the app: the same texts, no links; the app has its own back.
 * As a slot it is the web's slot-survey: one form of a battery, without prior answers, and the app
 * opens the next one after `submitted`.
 */
@Component({
  selector: 'app-take-form',
  imports: [RecordedSurvey],
  template: `
    @if (waits()) {
      <div
        class="flex flex-col items-center gap-3 p-6 text-center"
        role="status"
        data-testid="take-saved"
      >
        <h1 class="text-2xl font-semibold">Saved on this phone</h1>
        <p class="text-[var(--color-muted-foreground)]">
          It will be sent when you are online.
          @if (slot()) {
            Then the next form opens.
          }
        </p>
      </div>
    } @else if (state() === 'sent' && !slot()) {
      <div class="flex flex-col items-center gap-3 p-6 text-center" data-testid="take-done">
        <h1 class="text-2xl font-semibold">Thank you!</h1>
        <p class="text-[var(--color-muted-foreground)]">Your answers were sent.</p>
      </div>
    } @else if (state() === 'sent') {
      <p class="p-6 text-center text-[var(--color-muted-foreground)]">Submitting…</p>
    } @else if (instance.isLoading() && !instance.hasValue()) {
      <p class="p-6 text-center text-[var(--color-muted-foreground)]">Loading form…</p>
    } @else if (!instance.hasValue() && !isMissing()) {
      <div class="flex flex-col items-center gap-4 p-6 text-center" data-testid="take-offline">
        <p class="font-medium text-red-600">The server does not answer.</p>
        <p class="max-w-md text-sm text-[var(--color-muted-foreground)]">
          This form is not saved on this phone. Open it when you are online.
        </p>
        <button
          type="button"
          class="rounded-md bg-[var(--color-primary)] px-6 py-3 text-sm font-medium text-[var(--color-primary-foreground)]"
          (click)="reload()"
        >
          Try again
        </button>
      </div>
    } @else if (!instance.hasValue()) {
      <!-- The text of the web's NotFoundHint; the app has the sign-in screen. -->
      <div class="flex flex-col items-center gap-4 p-6 text-center" data-testid="take-not-found">
        <p class="font-medium text-red-600">Form not found.</p>
        <p class="max-w-md text-sm text-[var(--color-muted-foreground)]">
          The link may be invalid, or the form has been removed or is private.
          @if (canSignIn()) {
            If it belongs to your organisation, sign in to open it.
          }
        </p>
        @if (canSignIn()) {
          <button
            type="button"
            class="rounded-md bg-[var(--color-primary)] px-6 py-3 text-sm font-medium text-[var(--color-primary-foreground)]"
            (click)="signIn()"
          >
            Sign in
          </button>
        }
      </div>
    } @else {
      @let q = instance.value();
      @if (slot() && (submitted() || q.submittedAt)) {
        <p class="p-6 text-center text-[var(--color-muted-foreground)]">Submitting…</p>
      } @else if (submitted()) {
        <div class="flex flex-col items-center gap-3 p-6 text-center" data-testid="take-done">
          <h1 class="text-2xl font-semibold">Thank you!</h1>
          <p class="text-[var(--color-muted-foreground)]">
            You have completed <span class="font-medium">{{ q.formType?.title ?? 'the form' }}</span
            >.
          </p>
        </div>
      } @else if (q.submittedAt) {
        <div class="flex flex-col items-center gap-3 p-6 text-center">
          <h1 class="text-2xl font-semibold">Already submitted</h1>
          <p class="text-[var(--color-muted-foreground)]">This form has already been completed.</p>
        </div>
      } @else if (submit.error()) {
        <div class="flex flex-col items-center gap-4 p-6">
          <p class="font-medium text-red-600">Something went wrong submitting your response.</p>
          <button
            type="button"
            class="text-sm text-[var(--color-primary)] underline"
            (click)="submit.reset()"
          >
            Try again
          </button>
        </div>
      } @else if (q.formType?.formJson; as json) {
        <div class="p-3">
          @if (state() === 'review') {
            <p
              role="alert"
              data-testid="take-review"
              class="mb-4 rounded-lg border border-red-600 px-3 py-2 text-sm text-red-600"
            >
              Other people changed this form after you completed it. Check the answers and complete
              it again.
            </p>
          }
          @if (!slot() && q.formType?.title; as title) {
            <h1 class="mb-4 text-xl font-semibold">{{ title }}</h1>
          }
          @if (!prior.isLoading()) {
            <app-recorded-survey
              [surveyJson]="json"
              [priorAnswers]="priorAnswers()"
              [link]="link()"
              (ready)="onReady()"
              (complete)="onComplete($event)"
              (submittedElsewhere)="instance.set($event)"
            />
          }
        </div>
      } @else {
        <p class="p-6 text-center text-[var(--color-muted-foreground)]">
          This form has no survey content yet.
        </p>
      }
    }
  `,
})
export class TakeForm {
  readonly link = input.required<ShareLink>()
  readonly slot = input(false)
  readonly canSignIn = input(false)
  /** Of a submit that .NET keeps. */
  readonly state = input<SubmitState | null>(null)
  private readonly api = inject(PublicService)
  private readonly channel = inject(NativeChannel)

  protected readonly instance = rxResource({
    params: () => (this.state() === 'saved' ? undefined : this.link()),
    stream: ({ params }) => this.api.getForm(params),
  })
  protected readonly prior = rxResource({
    params: () => (this.slot() || this.state() === 'saved' ? undefined : this.link()),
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
  /** .NET answered the submit of this page with "saved". */
  private readonly saved = signal(false)
  protected readonly waits = computed(
    () => this.state() === 'saved' || (this.saved() && this.state() !== 'sent'),
  )

  constructor() {
    effect(() => {
      if (this.slot() && this.state() === 'sent') this.channel.send({ type: 'submitted' })
    })
    // Someone else submitted this form of the battery: go on to the next one.
    effect(() => {
      if (!this.slot() || !this.instance.hasValue() || !this.instance.value().submittedAt) return
      this.channel.send({ type: 'submitted' })
    })
  }

  /** The server said so, and not only that nobody could be asked. */
  protected readonly isMissing = computed(() => isRefusal(this.instance.error()))

  protected reload() {
    this.instance.reload()
    this.prior.reload()
  }

  protected onReady() {
    this.channel.send({ type: 'ready' })
  }

  protected signIn() {
    this.channel.send({ type: 'sign-in' })
  }

  protected async onComplete(data: object) {
    const answers = data as Record<string, unknown>
    const json = this.instance.value()?.formType?.formJson
    const metrics = Object.fromEntries(
      (json ? evaluateMetrics(json, answers) : []).map((m) => [m.name, m.value]),
    )
    const answer = await this.submit.run(answers, metrics).catch(() => undefined)
    if (answer && 'savedOnPhone' in answer) return this.saved.set(true)
    if (this.submit.success()) {
      this.submitted.set(true)
      this.channel.send({ type: 'submitted' })
      return
    }
    // Someone else may have submitted the form first; then a retry can never succeed.
    const form = await firstValueFrom(this.api.getForm(this.link())).catch(() => null)
    if (form?.submittedAt) this.instance.set(form)
  }
}
