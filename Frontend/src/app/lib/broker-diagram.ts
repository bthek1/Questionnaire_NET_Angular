import type { Broker } from '@/types'

// Places the parts of RabbitMQ in four columns, in the direction a message travels:
// publishers -> exchanges -> queues -> consumers. Pure, so the specs need no browser.

export interface DiagramNode {
  id: string
  kind: 'publisher' | 'exchange' | 'queue' | 'consumer'
  x: number
  y: number
  width: number
  title: string
  subtitle: string
  detail: string
  /** A dead-letter queue that holds messages: someone has to look at them. */
  alert: boolean
}

export interface DiagramEdge {
  id: string
  path: string
  label: string
  labelX: number
  labelY: number
  /** Messages flow through it now. */
  active: boolean
  /** The way of failed messages to their dead-letter queue. */
  deadLetter: boolean
}

export interface Diagram {
  width: number
  height: number
  nodes: DiagramNode[]
  edges: DiagramEdge[]
}

export const COLUMNS = {
  publisher: { x: 1, width: 188, title: 'Publishers' },
  exchange: { x: 239, width: 150, title: 'Exchange' },
  queue: { x: 529, width: 200, title: 'Queues' },
  consumer: { x: 790, width: 188, title: 'Consumers' },
} as const
export const NODE_HEIGHT = 62
const WIDTH = 980
const TOP = 34
const PITCH = NODE_HEIGHT + 34

type Queue = Broker['queues'][number]
type Channel = Broker['channels'][number]

/** "form-builder OwnerEmailWorker laptop 42" (RabbitMqService) reads better in two lines. */
function client(name: string) {
  const own = /^form-builder (\S+) (.+)$/.exec(name)
  return own ? { title: own[1], subtitle: own[2] } : { title: name, subtitle: '' }
}

/** The queue that gets the failed messages of `queue`, through the default exchange. */
function deadLetterQueue(queue: Queue) {
  const value = (name: string) => queue.arguments.find((a) => a.name === name)?.value
  return value('x-dead-letter-exchange') === '' ? value('x-dead-letter-routing-key') : undefined
}

/** Queues of one exchange together, and each dead-letter queue right below its first source. */
function order(broker: Broker): Queue[] {
  const byName = new Map(broker.queues.map((q) => [q.name, q]))
  const bound = broker.exchanges.flatMap((e) => e.bindings.map((b) => b.destination))
  const dead = new Set(broker.queues.map(deadLetterQueue))
  const sources = broker.queues.map((q) => q.name).filter((name) => !dead.has(name))
  const ordered = new Set<Queue>()
  for (const name of [...bound, ...sources, ...byName.keys()]) {
    for (let q = byName.get(name); q && !ordered.has(q); ) {
      ordered.add(q)
      q = byName.get(deadLetterQueue(q) ?? '')
    }
  }
  return [...ordered]
}

export function brokerDiagram(broker: Broker): Diagram {
  const nodes: DiagramNode[] = []
  const edges: DiagramEdge[] = []

  const place = (
    kind: DiagramNode['kind'],
    id: string,
    y: number,
    text: Pick<DiagramNode, 'title' | 'subtitle' | 'detail'>,
    alert = false,
  ) => {
    const { x, width } = COLUMNS[kind]
    const node = { id: `${kind}:${id}`, kind, x, y, width, alert, ...text }
    nodes.push(node)
    return node
  }
  const connect = (from: DiagramNode, to: DiagramNode, active: boolean, label = '') => {
    const [x1, y1] = [from.x + from.width, from.y + NODE_HEIGHT / 2]
    const [x2, y2] = [to.x, to.y + NODE_HEIGHT / 2]
    const middle = (x1 + x2) / 2
    edges.push({
      id: `${from.id}>${to.id}`,
      path: `M${x1},${y1} C${middle},${y1} ${middle},${y2} ${x2},${y2}`,
      label,
      labelX: middle,
      // Above the middle of the line, where the curve is steepest.
      labelY: (y1 + y2) / 2 - 8,
      active,
      deadLetter: false,
    })
  }

  // Queues set the rows: one per consumer, so their lines never cross.
  const queues = new Map<string, DiagramNode>()
  let row = 0
  const ordered = order(broker)
  const dead = new Set(ordered.map(deadLetterQueue))
  for (const q of ordered) {
    const channels = broker.channels.filter((c) => c.queues.includes(q.name))
    const rows = Math.max(1, channels.length)
    const node = place(
      'queue',
      q.name,
      TOP + (row + (rows - 1) / 2) * PITCH,
      {
        title: q.name,
        subtitle: `${q.type}, ${q.durable ? 'durable' : 'temporary'}`,
        detail: `${q.ready} ready, ${q.unacknowledged} unacknowledged`,
      },
      dead.has(q.name) && q.ready > 0,
    )
    queues.set(q.name, node)
    channels.forEach((c: Channel, i) => {
      const consumer = place('consumer', `${c.name}:${q.name}`, TOP + (row + i) * PITCH, {
        ...client(c.client),
        detail: c.prefetch ? `prefetch ${c.prefetch}` : 'no prefetch limit',
      })
      connect(node, consumer, q.deliverRate > 0 && c.deliverRate > 0)
    })
    row += rows
  }
  for (const q of ordered) {
    const [from, to] = [queues.get(q.name)!, queues.get(deadLetterQueue(q) ?? '')]
    if (!to || to === from) continue
    const x = from.x + from.width / 2
    edges.push({
      id: `${from.id}>dead`,
      path: `M${x},${from.y + NODE_HEIGHT} V${to.y}`,
      label: 'failed',
      labelX: x + 24,
      labelY: from.y + NODE_HEIGHT + 20,
      active: false,
      deadLetter: true,
    })
  }

  const middleOf = (parts: DiagramNode[]) =>
    parts.reduce((sum, p) => sum + p.y, 0) / Math.max(1, parts.length)
  let free = TOP
  const exchanges = broker.exchanges.map((e) => {
    const keys = new Map<DiagramNode, string[]>()
    for (const b of e.bindings) {
      const queue = queues.get(b.destination)
      if (queue) keys.set(queue, [...(keys.get(queue) ?? []), b.routingKey])
    }
    const y = Math.max(free, keys.size ? middleOf([...keys.keys()]) : free)
    free = y + PITCH
    const node = place('exchange', e.name, y, {
      title: e.name,
      subtitle: `${e.type}, ${e.durable ? 'durable' : 'temporary'}`,
      detail: keys.size ? '' : 'no queue bound',
    })
    for (const [queue, routingKeys] of keys) {
      const rate = broker.queues.find((q) => `queue:${q.name}` === queue.id)!.publishRate
      connect(node, queue, rate > 0, routingKeys.join(', '))
    }
    return node
  })

  // Confirms are only for publishing, so such a channel publishes even if it has not yet.
  const publishers = broker.channels.filter((c) => c.confirms || c.published > 0)
  const center = exchanges.length ? middleOf(exchanges) : TOP
  const first = Math.max(TOP, center - ((publishers.length - 1) / 2) * PITCH)
  publishers.forEach((c, i) => {
    const node = place('publisher', c.name, first + i * PITCH, {
      ...client(c.client),
      detail: `${c.published} published`,
    })
    // RabbitMQ does not say which exchange a channel publishes to. One exchange leaves no doubt.
    if (exchanges.length === 1) connect(node, exchanges[0], c.publishRate > 0)
  })

  const bottom = Math.max(TOP, ...nodes.map((n) => n.y + NODE_HEIGHT))
  return { width: WIDTH, height: bottom + 2, nodes, edges }
}
