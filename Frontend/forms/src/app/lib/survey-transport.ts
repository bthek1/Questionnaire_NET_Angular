import { InjectionToken } from '@angular/core'
import { of, type Observable } from 'rxjs'
import type { ShareLink } from '@/api/public.service'
import type { FormSignalDto } from '@/types'
import { FormStream } from './form-stream'
import type { RespondentCommand } from './respondent-commands'

/** What `FormStream` does: open is a no-op while a stream is open, close may be called any time. */
export interface SignalStream {
  open(url: string): void
  close(): void
}

export interface PageEvents {
  shown(): void
  /** Not on screen, but it may come back. Send now what is unsent. */
  hidden(): void
  /** The page goes away. Its last chance to send. */
  closed(): void
  /** A closed page came back with its state. */
  reopened(): void
}

export interface PageLifecycle {
  readonly hidden: boolean
  /** Returns the function that stops watching. */
  watch(on: PageEvents): () => void
}

/** What changed in the commands that the server has not confirmed. */
export interface UnsentChange {
  /** The server has every command up to this seq. */
  through: number
  /** New ones, or with `replace` all of them: a merge gave them new seqs. */
  commands: readonly RespondentCommand[]
  replace: boolean
}

/** Keeps the unsent commands of a form where they outlive the page. */
export interface UnsentStore {
  /** What an earlier visit could not send. Emits once and never fails. */
  load(link: ShareLink): Observable<RespondentCommand[]>
  save(link: ShareLink, change: UnsentChange): void
}

/**
 * What `RecordedSurvey` needs from its surroundings besides `HttpClient`. In a browser: an
 * `EventSource`, a keepalive fetch and the document's events. In the mobile app .NET does all three.
 */
export interface SurveyTransport {
  readonly page: PageLifecycle
  stream(onSignal: (signal: FormSignalDto) => void): SignalStream
  /** Fire and forget, and survives the page closing. */
  beacon(url: string, body: unknown): void
  readonly unsent: UnsentStore
}

const browserPage: PageLifecycle = {
  get hidden() {
    return document.hidden
  },
  watch(on) {
    const onVisibility = () => (document.visibilityState === 'hidden' ? on.hidden() : on.shown())
    // pagehide, not visibilitychange: switching tabs hides the page but does not close it.
    const onPageHide = () => on.closed()
    // Only a page restored from the back/forward cache; the first load also fires pageshow.
    const onPageShow = (e: PageTransitionEvent) => {
      if (e.persisted) on.reopened()
    }
    document.addEventListener('visibilitychange', onVisibility)
    window.addEventListener('pagehide', onPageHide)
    window.addEventListener('pageshow', onPageShow)
    return () => {
      document.removeEventListener('visibilitychange', onVisibility)
      window.removeEventListener('pagehide', onPageHide)
      window.removeEventListener('pageshow', onPageShow)
    }
  },
}

const KEEPALIVE_BYTES = 60 * 1024

export const browserTransport: SurveyTransport = {
  page: browserPage,
  // A browser keeps nothing: the web app does not work offline.
  unsent: { load: () => of([]), save: () => undefined },
  stream: (onSignal) => new FormStream(onSignal),
  beacon: (url, body) => {
    const json = JSON.stringify(body)
    void fetch(url, {
      method: 'POST',
      // A browser refuses a keepalive body over 64 KB. Without it a photo still gets through
      // when the page is only hidden; when the page closes, the browser may cut it off.
      keepalive: new Blob([json]).size < KEEPALIVE_BYTES,
      headers: { 'Content-Type': 'application/json' },
      body: json,
    }).catch(() => undefined)
  },
}

export const SURVEY_TRANSPORT = new InjectionToken<SurveyTransport>('SURVEY_TRANSPORT', {
  factory: () => browserTransport,
})
