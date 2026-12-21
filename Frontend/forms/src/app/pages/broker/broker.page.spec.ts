import type { Broker } from '@/types'
import { renderPage } from '@/testing/page'
import { BrokerPage, REFRESH_MS } from './broker.page'

const broker: Broker = {
  readAt: '2026-06-01T12:00:00Z',
  cluster: 'rabbit@rabbitmq',
  version: '4.4.1',
  nodes: [
    {
      name: 'rabbit@rabbitmq',
      running: true,
      uptimeSeconds: 7200,
      memoryUsed: 119_865_344,
      memoryLimit: 314_572_800,
      memoryAlarm: false,
      diskFree: 12_858_888_192,
      diskFreeLimit: 50_000_000,
      diskAlarm: false,
    },
  ],
  connections: [
    {
      name: '172.18.0.1:33106 -> 172.18.0.3:5672',
      client: 'form-builder OwnerEmailWorker host 1',
      user: 'form_builder',
      state: 'running',
      protocol: 'AMQP 0-9-1',
      tls: false,
      channels: 1,
      heartbeatSeconds: 60,
      connectedAt: '2026-06-01T11:00:00Z',
      receivedBytesRate: 2048,
      sentBytesRate: 0,
    },
  ],
  channels: [
    {
      name: '172.18.0.1:33106 -> 172.18.0.3:5672 (1)',
      client: 'form-builder OwnerEmailWorker host 1',
      number: 1,
      state: 'running',
      confirms: false,
      prefetch: 10,
      queues: ['owner-email'],
      unacknowledged: 2,
      published: 0,
      publishRate: 0,
      deliverRate: 1.25,
    },
  ],
  queues: [
    {
      name: 'owner-email',
      type: 'quorum',
      state: 'running',
      durable: true,
      exclusive: false,
      autoDelete: false,
      ready: 4,
      unacknowledged: 2,
      consumers: 1,
      publishRate: 12,
      deliverRate: 0,
      arguments: [{ name: 'x-delivery-limit', value: '4' }],
    },
  ],
  exchanges: [
    {
      name: 'form-events',
      type: 'topic',
      durable: true,
      bindings: [{ routingKey: 'form.submitted', destination: 'owner-email' }],
    },
    { name: 'unused', type: 'fanout', durable: false, bindings: [] },
  ],
  settings: [{ name: 'Default queue type', value: 'classic' }],
}

async function render() {
  const page = await renderPage(BrokerPage)
  const el = page.fixture.nativeElement as HTMLElement
  const part = (id: string) =>
    el.querySelector(`[data-testid=broker-${id}]`)?.textContent?.replace(/\s+/g, ' ') ?? ''
  return { ...page, el, part }
}

describe('BrokerPage', () => {
  afterEach(() => vi.useRealTimers())

  it('shows placeholders while it loads', async () => {
    const { el, http } = await render()
    expect(el.querySelector('app-skeleton')).not.toBeNull()
    http.match(() => true)
  })

  it('shows connections, channels, queues, exchanges and settings', async () => {
    const { respond, part } = await render()
    await respond('GET', '/broker', broker)

    expect(part('diagram')).toContain('OwnerEmailWorker')
    expect(part('diagram')).toContain('form.submitted')
    expect(part('totals')).toContain('Messages ready4')
    expect(part('totals')).toContain('Unacknowledged2')
    expect(part('connections')).toContain('form-builder OwnerEmailWorker host 1')
    expect(part('connections')).toContain('60 s')
    expect(part('connections')).toContain('2.0 KB/s')
    expect(part('channels')).toContain('1.3/s')
    expect(part('queues')).toContain('quorum, durable')
    expect(part('queues')).toContain('x-delivery-limit:4')
    expect(part('exchanges')).toContain('form.submittedowner-email')
    expect(part('exchanges')).toContain('No bindings')
    expect(part('settings')).toContain('up for 2h')
    expect(part('settings')).toContain('114 MB used. Publishers are blocked above 300 MB.')
    expect(part('settings')).toContain('Default queue typeclassic')
    expect(part('settings')).not.toContain('alarm')
  })

  it('names the empty tables, an unlimited prefetch and the alarms', async () => {
    const { respond, part, http, fixture, settle } = await render()
    const node = { ...broker.nodes[0], memoryAlarm: true, diskAlarm: true, running: false }
    await respond('GET', '/broker', {
      ...broker,
      nodes: [node],
      connections: [],
      queues: [],
      exchanges: [],
      channels: [{ ...broker.channels[0], prefetch: 0, state: '' }],
    })
    expect(part('connections')).toContain('No connections.')
    expect(part('queues')).toContain('No queues.')
    expect(part('exchanges')).toContain('No exchanges of the app.')
    expect(part('channels')).toContain('no limit')
    expect(part('channels')).toContain('starting')
    expect(part('settings')).toContain('Memory alarm')
    expect(part('settings')).toContain('Disk alarm')
    expect(part('settings')).toContain('not running')
    fixture.destroy()
    await settle()
    http.verify()
  })

  it('shows why the API refuses', async () => {
    const { http, settle, el } = await render()
    http
      .expectOne('/api/broker')
      .flush({ detail: 'Your account may not see RabbitMQ.' }, { status: 403, statusText: 'No' })
    await settle()
    expect(el.querySelector('[role=alert]')!.textContent).toContain(
      'Your account may not see RabbitMQ.',
    )
    expect(el.querySelector('app-skeleton')).toBeNull()
  })

  it('keeps the last state when RabbitMQ stops answering, and recovers', async () => {
    const { respond, button, settle, el, part } = await render()
    await respond('GET', '/broker', broker)

    button('Refresh')[0].click()
    await settle()
    await respond('GET', '/broker', 503)
    expect(el.querySelector('[role=alert]')!.textContent).toContain('The page shows the state from')
    expect(part('queues')).toContain('owner-email')

    button('Refresh')[0].click()
    await settle()
    await respond('GET', '/broker', broker)
    expect(el.querySelector('[role=alert]')).toBeNull()
  })

  it('refreshes by itself while visible, one request at a time', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
    const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(false)
    const { respond, settle, http, fixture } = await render()
    vi.advanceTimersByTime(REFRESH_MS)
    await settle()
    await respond('GET', '/broker', broker)

    hidden.mockReturnValue(true)
    vi.advanceTimersByTime(REFRESH_MS)
    await settle()
    http.expectNone('/api/broker')

    hidden.mockReturnValue(false)
    vi.advanceTimersByTime(REFRESH_MS)
    await settle()
    await respond('GET', '/broker', broker)

    fixture.destroy()
    vi.advanceTimersByTime(REFRESH_MS)
    http.expectNone('/api/broker')
    hidden.mockRestore()
  })
})
