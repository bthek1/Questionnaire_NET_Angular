import { InjectionToken } from '@angular/core'
import type { FormSignalDto } from '@/types'
import { FormStream } from './form-stream'

/** What `FormStream` does: open is a no-op while a stream is open, close may be called any time. */
export interface SignalStream {
  open(url: string): void
  close(): void
}

/**
 * The two ways `RecordedSurvey` reaches the server outside `HttpClient`. In a browser: an
 * `EventSource` and a keepalive fetch. The mobile app's survey bundle sends both through .NET.
 */
export interface SurveyTransport {
  stream(onSignal: (signal: FormSignalDto) => void): SignalStream
  /** Fire and forget, and survives the page closing. */
  beacon(url: string, body: unknown): void
}

export const browserTransport: SurveyTransport = {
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
