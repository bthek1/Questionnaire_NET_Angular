import { InjectionToken } from '@angular/core'
import type { FormSignalDto } from '@/types'
import { FormStream } from './form-stream'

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

/**
 * What `RecordedSurvey` needs from its surroundings besides `HttpClient`. In a browser: an
 * `EventSource`, a keepalive fetch and the document's events. In the mobile app .NET does all three.
 */
export interface SurveyTransport {
  readonly page: PageLifecycle
  stream(onSignal: (signal: FormSignalDto) => void): SignalStream
  /** Fire and forget, and survives the page closing. */
  beacon(url: string, body: unknown): void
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

export const browserTransport: SurveyTransport = {
  page: browserPage,
  stream: (onSignal) => new FormStream(onSignal),
  beacon: (url, body) =>
    void fetch(url, {
      method: 'POST',
      keepalive: true,
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    }).catch(() => undefined),
}

export const SURVEY_TRANSPORT = new InjectionToken<SurveyTransport>('SURVEY_TRANSPORT', {
  factory: () => browserTransport,
})
