import type { FormEvent } from './form-events'

/** Matches FormEventLimits.BatchSize on the backend. */
export const BATCH_SIZE = 500

export interface EventSink {
  send(events: FormEvent[]): Promise<void>
  /** Fire and forget, and survives the page closing (fetch keepalive). */
  beacon(events: FormEvent[]): void
}

/**
 * Queues events and sends them in order. A failed batch stays queued and goes out again
 * with the next flush; the backend ignores seqs it already stored, so resending is safe.
 */
export class EventBuffer {
  private pending: FormEvent[] = []
  private queue: Promise<boolean> = Promise.resolve(true)
  /** Failed sends so far, for reporting. */
  failures = 0

  constructor(private readonly sink: EventSink) {}

  get size() {
    return this.pending.length
  }

  push(event: FormEvent) {
    this.pending.push(event)
  }

  /** Resolves true when nothing is left to send. Calls run one after another. */
  flush(): Promise<boolean> {
    this.queue = this.queue.then(() => this.sendAll())
    return this.queue
  }

  /** For page hide: the events stay queued, so a normal flush still sends them later. */
  beacon() {
    if (this.pending.length) this.sink.beacon(this.pending.slice(0, BATCH_SIZE))
  }

  private async sendAll(): Promise<boolean> {
    while (this.pending.length) {
      const batch = this.pending.slice(0, BATCH_SIZE)
      try {
        await this.sink.send(batch)
      } catch {
        this.failures++
        return false
      }
      // Events pushed during the send sit behind this batch, so drop only the batch.
      this.pending = this.pending.slice(batch.length)
    }
    return true
  }
}
