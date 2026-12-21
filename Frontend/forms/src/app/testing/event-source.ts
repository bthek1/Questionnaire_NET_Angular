import type { FormSignalDto } from '@/types'

/** Stands in for the browser's EventSource. Install with `vi.stubGlobal('EventSource', ...)`. */
export class FakeEventSource extends EventTarget {
  static readonly CLOSED = 2
  static all: FakeEventSource[] = []
  readyState = 1

  constructor(readonly url: string) {
    super()
    FakeEventSource.all.push(this)
  }

  static get open() {
    return FakeEventSource.all.filter((s) => s.readyState !== FakeEventSource.CLOSED)
  }

  close() {
    this.readyState = FakeEventSource.CLOSED
  }

  changed(signal: Partial<FormSignalDto>) {
    const data = JSON.stringify({ seq: null, submitted: false, ...signal })
    this.dispatchEvent(new MessageEvent('changed', { data }))
  }
}
