import { Component, computed, input } from '@angular/core'
import { COLUMNS, NODE_HEIGHT, brokerDiagram } from '@/lib/broker-diagram'
import type { Broker } from '@/types'

const MAX_CHARS = { publisher: 26, exchange: 20, queue: 28, consumer: 26 }

/** How a message travels through RabbitMQ now. The tables on the page hold the same data as text. */
@Component({
  selector: 'app-broker-diagram',
  host: { class: 'block' },
  template: `
    <section class="space-y-2" aria-labelledby="diagram-heading">
      <h2 id="diagram-heading" class="text-lg font-medium">Message flow</h2>
      <div class="overflow-x-auto rounded-lg border bg-[var(--color-card)] p-4">
        <svg
          data-testid="broker-diagram"
          role="img"
          aria-label="Message flow from publishers through exchanges and queues to consumers"
          class="w-full min-w-[820px]"
          [attr.viewBox]="'0 0 ' + diagram().width + ' ' + diagram().height"
        >
          <defs>
            <marker
              id="broker-arrow"
              viewBox="0 0 10 10"
              refX="9"
              refY="5"
              markerWidth="7"
              markerHeight="7"
              orient="auto"
            >
              <path d="M0,0 L10,5 L0,10 z" fill="context-stroke" />
            </marker>
          </defs>
          @for (column of columns; track column.title) {
            <text
              [attr.x]="column.x"
              y="14"
              class="fill-[var(--color-muted-foreground)] text-[12px] font-medium"
            >
              {{ column.title }}
            </text>
          }
          @for (edge of diagram().edges; track edge.id) {
            <path
              data-testid="broker-edge"
              [attr.d]="edge.path"
              fill="none"
              marker-end="url(#broker-arrow)"
              [attr.stroke-dasharray]="edge.deadLetter ? '5 4' : null"
              [attr.stroke-width]="edge.active ? 2.5 : 1.5"
              [class]="edge.active ? 'stroke-green-600' : 'stroke-slate-400'"
            />
            @if (edge.label) {
              <text
                [attr.x]="edge.labelX"
                [attr.y]="edge.labelY"
                text-anchor="middle"
                paint-order="stroke"
                stroke-width="4"
                class="fill-[var(--color-foreground)] stroke-[var(--color-card)] text-[12px]"
              >
                {{ edge.label }}
              </text>
            }
          }
          @for (node of diagram().nodes; track node.id) {
            <g [attr.data-testid]="'broker-' + node.kind">
              <title>{{ node.title }} {{ node.subtitle }}</title>
              <rect
                [attr.x]="node.x"
                [attr.y]="node.y"
                [attr.width]="node.width"
                [attr.height]="height"
                rx="6"
                stroke-width="1.5"
                [class]="node.alert ? 'fill-red-50 stroke-red-600' : fill[node.kind]"
              />
              <text
                [attr.x]="node.x + 10"
                [attr.y]="node.y + 20"
                class="fill-[var(--color-foreground)] text-[13px] font-medium"
              >
                {{ short(node.title, node.kind) }}
              </text>
              <text
                [attr.x]="node.x + 10"
                [attr.y]="node.y + 36"
                class="fill-[var(--color-muted-foreground)] text-[11px]"
              >
                {{ short(node.subtitle, node.kind) }}
              </text>
              <text
                [attr.x]="node.x + 10"
                [attr.y]="node.y + 52"
                class="text-[11px]"
                [class]="node.alert ? 'fill-red-700' : 'fill-[var(--color-foreground)]'"
              >
                {{ node.detail }}
              </text>
            </g>
          }
        </svg>
      </div>
      <p class="text-xs text-[var(--color-muted-foreground)]">
        Green lines carry messages now. The text on a line is its routing key. A dashed line takes
        messages that failed every attempt.
      </p>
    </section>
  `,
})
export class BrokerDiagram {
  readonly broker = input.required<Broker>()
  protected readonly diagram = computed(() => brokerDiagram(this.broker()))
  protected readonly columns = Object.values(COLUMNS)
  protected readonly height = NODE_HEIGHT
  protected readonly fill = {
    publisher: 'fill-sky-50 stroke-sky-600',
    exchange: 'fill-orange-50 stroke-orange-500',
    queue: 'fill-slate-50 stroke-slate-500',
    consumer: 'fill-violet-50 stroke-violet-500',
  }

  /** SVG text does not wrap. The full text is in the tooltip and in the tables. */
  protected short(text: string, kind: keyof typeof MAX_CHARS) {
    const max = MAX_CHARS[kind]
    return text.length > max ? `${text.slice(0, max - 3)}...` : text
  }
}
