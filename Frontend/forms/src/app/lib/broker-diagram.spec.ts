import type { Broker } from '@/types'
import { NODE_HEIGHT, brokerDiagram } from './broker-diagram'

const channel = (client: string, over: Partial<Broker['channels'][number]> = {}) => ({
  name: `${client} (1)`,
  client,
  number: 1,
  state: 'running',
  confirms: false,
  prefetch: 0,
  queues: [] as string[],
  unacknowledged: 0,
  published: 0,
  publishRate: 0,
  deliverRate: 0,
  ...over,
})

const queue = (name: string, over: Partial<Broker['queues'][number]> = {}) => ({
  name,
  type: 'quorum',
  state: 'running',
  durable: true,
  exclusive: false,
  autoDelete: false,
  ready: 0,
  unacknowledged: 0,
  consumers: 0,
  publishRate: 0,
  deliverRate: 0,
  arguments: [] as { name: string; value: string }[],
  ...over,
})

const deadLetters = (to: string) => [
  { name: 'x-dead-letter-exchange', value: '' },
  { name: 'x-dead-letter-routing-key', value: to },
]

const broker = (over: Partial<Broker> = {}): Broker => ({
  readAt: '2026-06-01T12:00:00Z',
  cluster: 'c',
  version: '4.4.1',
  nodes: [],
  connections: [],
  settings: [],
  channels: [
    channel('form-builder OutboxDispatcher laptop 42', { confirms: true }),
    channel('form-builder OwnerEmailWorker laptop 42', { queues: ['mail'], prefetch: 10 }),
    channel('form-builder Signals laptop 42', {
      queues: ['live'],
      published: 3,
      publishRate: 1,
      deliverRate: 1,
    }),
  ],
  // A dead-letter queue that sorts before its source.
  queues: [
    queue('a.dead'),
    queue('live', { durable: false, publishRate: 1, deliverRate: 1 }),
    queue('mail', { arguments: deadLetters('a.dead') }),
  ],
  exchanges: [
    {
      name: 'events',
      type: 'topic',
      durable: true,
      bindings: [
        { routingKey: 'form.*', destination: 'live' },
        { routingKey: 'form.submitted', destination: 'mail' },
      ],
    },
  ],
  ...over,
})

const titles = (b: Broker, kind: string) =>
  brokerDiagram(b)
    .nodes.filter((n) => n.kind === kind)
    .map((n) => n.title)

describe('brokerDiagram', () => {
  it('places publishers, exchange, queues and consumers', () => {
    const b = broker()
    expect(titles(b, 'publisher')).toEqual(['OutboxDispatcher', 'Signals'])
    expect(titles(b, 'exchange')).toEqual(['events'])
    expect(titles(b, 'queue')).toEqual(['live', 'mail', 'a.dead'])
    expect(titles(b, 'consumer')).toEqual(['Signals', 'OwnerEmailWorker'])
    const worker = brokerDiagram(b).nodes.find((n) => n.title === 'OwnerEmailWorker')!
    expect([worker.subtitle, worker.detail]).toEqual(['laptop 42', 'prefetch 10'])
  })

  it('labels the routes and marks the ones that carry messages', () => {
    const { edges } = brokerDiagram(broker())
    const route = (label: string) => edges.find((e) => e.label === label)!
    expect(route('form.*').active).toBe(true)
    expect(route('form.submitted').active).toBe(false)
    expect(edges.filter((e) => e.deadLetter).map((e) => e.id)).toEqual(['queue:mail>dead'])
    // 2 publishers, 2 routes, 2 consumers, 1 dead letter.
    expect(edges).toHaveLength(7)
  })

  it('never puts one box over another, with several consumers and exchanges', () => {
    const b = broker({
      channels: ['a', 'b', 'c'].map((n) => channel(n, { queues: ['live'], published: 1 })),
      exchanges: [
        ...broker().exchanges,
        { name: 'second', type: 'fanout', durable: false, bindings: [] },
        {
          name: 'third',
          type: 'direct',
          durable: true,
          bindings: [
            { routingKey: 'x', destination: 'mail' },
            { routingKey: 'y', destination: 'mail' },
            { routingKey: 'z', destination: 'another-exchange' },
          ],
        },
      ],
    })
    const { nodes, edges, height } = brokerDiagram(b)
    for (const n of nodes) {
      expect(n.y + NODE_HEIGHT).toBeLessThanOrEqual(height)
      for (const other of nodes) {
        if (other === n || other.kind !== n.kind) continue
        expect(Math.abs(other.y - n.y)).toBeGreaterThanOrEqual(NODE_HEIGHT)
      }
    }
    expect(edges.some((e) => e.label === 'x, y')).toBe(true)
    expect(nodes.find((n) => n.title === 'second')!.detail).toBe('no queue bound')
    // With several exchanges, RabbitMQ does not tell where a publisher sends.
    expect(edges.some((e) => e.id.startsWith('publisher'))).toBe(false)
  })

  it('warns about dead letters only', () => {
    const b = broker()
    b.queues[0].ready = 2
    b.queues[1].ready = 5
    const alerts = brokerDiagram(b).nodes.filter((n) => n.alert)
    expect(alerts.map((n) => n.title)).toEqual(['a.dead'])
  })

  it('draws an empty broker, and queues that dead-letter to each other', () => {
    expect(brokerDiagram(broker({ channels: [], queues: [], exchanges: [] })).nodes).toEqual([])
    const loop = broker({
      channels: [],
      exchanges: [],
      queues: [
        queue('a', { arguments: deadLetters('b') }),
        queue('b', { arguments: deadLetters('a') }),
      ],
    })
    expect(titles(loop, 'queue')).toEqual(['a', 'b'])
  })
})
