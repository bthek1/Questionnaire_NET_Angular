import type { RespondentCommand } from './respondent-commands'

/** Matches RespondentLimits.BatchSize on the backend. */
export const BATCH_SIZE = 500
/** A server reads 30 MB of a request at most. A larger command goes alone. */
export const BATCH_CHARS = 8 * 1024 * 1024

export interface CommandSink {
  send(events: RespondentCommand[]): Promise<void>
  /** Fire and forget, and survives the page closing (fetch keepalive). */
  beacon(events: RespondentCommand[]): void
  /**
   * Loads what others stored, and may `replace` the queue. Resolves true when there was
   * something new, so a refused batch is worth sending again.
   */
  pull(): Promise<boolean>
}

/** Each retry needs another person to write first, so a few are plenty. */
const MAX_RETRIES = 5

/**
 * Queues events and sends them in order. A failed batch stays queued and goes out again
 * with the next flush; the backend ignores events it already stored, so resending is safe.
 * It refuses a batch when someone else took its seqs: the queue then pulls and tries again.
 */
export class CommandBuffer {
  private pending: RespondentCommand[] = []
  private queue: Promise<boolean> = Promise.resolve(true)
  /** Failed sends so far, for reporting. */
  failures = 0

  constructor(private readonly sink: CommandSink) {}

  get size() {
    return this.pending.length
  }

  push(event: RespondentCommand) {
    this.pending.push(event)
  }

  /** Resolves true when nothing is left to send. Calls run one after another. */
  flush(): Promise<boolean> {
    this.queue = this.queue.then(() => this.sendAll())
    return this.queue
  }

  /** Loads what others stored, between sends and never during one. */
  pull(): Promise<boolean> {
    const result = this.queue.then(() => this.sink.pull())
    this.queue = result
    return result
  }

  /** The unsent events with new seqs. Only `sink.pull` may call it. */
  replace(pending: RespondentCommand[]) {
    this.pending = [...pending]
  }

  /** For page hide: the events stay queued, so a normal flush still sends them later. */
  beacon() {
    if (this.pending.length) this.sink.beacon(this.nextBatch())
  }

  private nextBatch(): RespondentCommand[] {
    let chars = 0
    const end = this.pending.findIndex(
      (e, i) => i === BATCH_SIZE || ((chars += JSON.stringify(e).length) > BATCH_CHARS && i > 0),
    )
    return end < 0 ? [...this.pending] : this.pending.slice(0, end)
  }

  private async sendAll(): Promise<boolean> {
    let retries = 0
    while (this.pending.length) {
      const batch = this.nextBatch()
      try {
        await this.sink.send(batch)
      } catch {
        this.failures++
        if (retries++ < MAX_RETRIES && (await this.sink.pull())) continue
        return false
      }
      // Events pushed during the send sit behind this batch, so drop only the batch.
      this.pending = this.pending.slice(batch.length)
    }
    return true
  }
}
