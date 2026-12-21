import type { FormSignalDto } from '@/types'

/**
 * Hears from the server that someone changed a form (Server-Sent Events). A signal holds no
 * answers, only the latest stored seq, so the listener loads the events itself.
 * The browser reconnects by itself, and each connection starts with the latest seq, so nothing
 * stays missed. It gives up after an error answer; `open` then starts again.
 */
export class FormStream {
  private source: EventSource | undefined = undefined

  constructor(private readonly onSignal: (signal: FormSignalDto) => void) {}

  /** Does nothing while a stream is open or reconnecting, or without EventSource (jsdom). */
  open(url: string) {
    if (typeof EventSource === 'undefined') return
    if (this.source && this.source.readyState !== EventSource.CLOSED) return
    this.source = new EventSource(url)
    this.source.addEventListener('changed', (e) =>
      this.onSignal(JSON.parse((e as MessageEvent<string>).data) as FormSignalDto),
    )
  }

  close() {
    this.source?.close()
    this.source = undefined
  }
}
