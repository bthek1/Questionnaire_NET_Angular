import { DOCUMENT, Component, computed, inject, linkedSignal } from '@angular/core'
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop'
import { filter, interval } from 'rxjs'
import { BrokerService } from '@/api/broker.service'
import { formatBytes, localDateTime, shortDuration } from '@/lib/format'
import type { Broker } from '@/types'
import { BrokerDiagram } from './broker-diagram'
import { ButtonDirective } from '@shared/ui/button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'

/** RabbitMQ collects its statistics every 5 s, so asking more often shows nothing new. */
export const REFRESH_MS = 5000

/** The state of RabbitMQ: connections, channels, queues, exchanges and settings. Read only. */
@Component({
  imports: [BrokerDiagram, ButtonDirective, Skeleton, StatusBadge],
  templateUrl: './broker.page.html',
})
export class BrokerPage {
  private document = inject(DOCUMENT)
  private service = inject(BrokerService)

  protected readonly localDateTime = localDateTime
  protected readonly formatBytes = formatBytes

  protected readonly state = rxResource({ stream: () => this.service.get() })
  /** The latest answer. It stays on screen while RabbitMQ does not answer. */
  protected readonly broker = linkedSignal<Broker | undefined, Broker | undefined>({
    source: () => (this.state.hasValue() ? this.state.value() : undefined),
    computation: (latest, previous) => latest ?? previous?.value,
  })
  protected readonly totals = computed(() => {
    const b = this.broker()
    if (!b) return []
    const sum = (pick: (q: Broker['queues'][number]) => number) =>
      b.queues.reduce((total, q) => total + pick(q), 0)
    return [
      { label: 'Connections', value: b.connections.length },
      { label: 'Channels', value: b.channels.length },
      { label: 'Queues', value: b.queues.length },
      { label: 'Messages ready', value: sum((q) => q.ready) },
      { label: 'Unacknowledged', value: sum((q) => q.unacknowledged) },
    ]
  })

  constructor() {
    interval(REFRESH_MS)
      .pipe(
        filter(() => !this.document.hidden && !this.state.isLoading()),
        takeUntilDestroyed(),
      )
      .subscribe(() => this.state.reload())
  }

  protected rate(perSecond: number) {
    return `${perSecond.toFixed(perSecond > 0 && perSecond < 10 ? 1 : 0)}/s`
  }

  protected uptime(seconds: number) {
    return shortDuration(seconds * 1000)
  }

  protected time(iso: string) {
    return new Date(iso).toLocaleTimeString()
  }

  protected queueFlags(q: Broker['queues'][number]) {
    const flags = [
      q.durable && 'durable',
      q.exclusive && 'exclusive',
      q.autoDelete && 'auto-delete',
    ]
    return [q.type, ...flags].filter(Boolean).join(', ')
  }
}
