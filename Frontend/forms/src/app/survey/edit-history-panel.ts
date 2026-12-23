import {
  Component,
  ElementRef,
  afterRenderEffect,
  computed,
  input,
  output,
  viewChild,
} from '@angular/core'
import { describeCommand, type RespondentCommand } from '@/lib/respondent-commands'
import { historyUsers, type HistoryUser } from '@/lib/history-users'
import { historyGraph, type GraphRow } from '@/lib/history-graph'
import { cn } from '@shared/lib/utils'

interface Label {
  label: string
  detail: string
  time: string
  /** An answer change, as opposed to navigation. */
  edit: boolean
}

type Row = Label & GraphRow & { seq: number; user: HistoryUser }
type Point = Row & { x: number; y: number }
/** Past points in a line, newest last: each one's parent is the one before it. */
interface Chain {
  /** The seq of the point it branches from: on the current timeline or on another chain. */
  fork: number
  points: Row[]
  lane: number
  /** The height above the fork that the chain and the chains off it need. */
  reach: number
}

/** Width of one graph lane and height of one timeline row, in px. */
const LANE = 20
const ROW = 40

/**
 * The event log as a clickable `git log --graph`, newest first. The current timeline, the path
 * to the latest answers, is the rightmost line, and each of its events is a row with text.
 * What a jump back left behind is a past timeline: dashed, to the left, and only dots. It
 * rises from the point the respondent went back to and may overlap later rows. A click asks
 * to show the state after that event; the one being shown cannot be clicked.
 * When several people changed the form, each has a colour, a legend entry and a name per row.
 */
@Component({
  selector: 'app-edit-history-panel',
  template: `
    <div class="flex items-center justify-between gap-2 border-b px-3 py-2">
      <h2 class="text-sm font-semibold">History</h2>
      <span class="text-xs text-[var(--color-muted-foreground)]"
        >{{ edits() }} {{ edits() === 1 ? 'edit' : 'edits' }}</span
      >
    </div>
    @if (several()) {
      <ul
        data-testid="history-users"
        aria-label="People in this history"
        class="flex flex-wrap gap-x-3 gap-y-1 border-b px-3 py-2 text-xs"
      >
        @for (user of users(); track user.label) {
          <li class="flex items-center gap-1.5">
            <span aria-hidden="true" [class]="'size-2.5 rounded-full ' + user.background"></span>
            {{ user.label }}
          </li>
        }
      </ul>
    }
    <div #list class="max-h-[60vh] overflow-y-auto p-2 lg:max-h-[calc(100vh-10rem)]">
      <div class="relative">
        <!-- Padding, not a margin on the first row, which would collapse through the box. -->
        <ol [style.padding-top.px]="layout().headroom">
          @for (row of layout().main; track row.seq) {
            <li [style.height.px]="ROW">
              <button
                type="button"
                data-testid="history-row"
                [attr.aria-current]="row.seq === currentSeq() ? 'step' : null"
                [disabled]="!interactive() || row.seq === currentSeq()"
                [class]="rowClass(row)"
                [style.padding-left.px]="gutter() + 6"
                (click)="jump.emit(row.seq)"
              >
                <span class="w-7 shrink-0 text-xs tabular-nums opacity-70">#{{ row.seq }}</span>
                <span class="min-w-0 flex-1">
                  <span class="block truncate font-medium">{{ row.label }}</span>
                  @if (row.detail) {
                    <span class="block truncate text-xs opacity-80">{{ row.detail }}</span>
                  }
                </span>
                <span class="shrink-0 text-right text-xs">
                  <span class="block tabular-nums opacity-70">{{ row.time }}</span>
                  @if (several()) {
                    <span
                      data-testid="history-user"
                      class="flex items-center justify-end gap-1 font-medium"
                    >
                      <span
                        aria-hidden="true"
                        [class]="'size-2 rounded-full ' + row.user.background"
                      ></span
                      >{{ row.user.label }}</span
                    >
                  }
                </span>
              </button>
            </li>
          }
        </ol>
        <!-- Above the rows, so a highlighted row does not hide the line. -->
        <svg
          aria-hidden="true"
          class="pointer-events-none absolute top-0 left-0 overflow-visible"
          [attr.width]="gutter()"
          [attr.height]="layout().height"
        >
          @for (line of layout().lines; track $index) {
            <path [attr.d]="line.d" [attr.class]="lineClass(line.past)" />
          }
          @for (p of layout().main; track p.seq) {
            <circle
              [attr.cx]="p.x"
              [attr.cy]="p.y"
              [attr.r]="p.edit ? 5 : 4"
              [attr.class]="dotClass(p)"
            />
          }
          <!-- One ring that moves, so a rewind or fast-forward glides along the graph. -->
          @if (ring(); as r) {
            <circle
              r="8"
              class="fill-none stroke-[var(--color-primary)] stroke-[1.5] transition-transform duration-100 ease-out motion-reduce:transition-none"
              [style.transform]="'translate(' + r.x + 'px, ' + r.y + 'px)'"
            />
          }
        </svg>
        @for (p of layout().past; track p.seq) {
          <button
            type="button"
            data-testid="history-point"
            data-overwritten
            [attr.aria-current]="p.seq === currentSeq() ? 'step' : null"
            [disabled]="!interactive() || p.seq === currentSeq()"
            [title]="tooltip(p)"
            class="group absolute z-10 flex size-4 -translate-x-1/2 -translate-y-1/2 items-center justify-center rounded-full focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--color-primary)] disabled:cursor-default"
            [style.left.px]="p.x"
            [style.top.px]="p.y"
            (click)="jump.emit(p.seq)"
          >
            <span
              aria-hidden="true"
              [class]="
                'size-2 rounded-full transition-transform group-enabled:group-hover:scale-150 ' +
                (several() ? p.user.background : 'bg-[var(--color-muted-foreground)]')
              "
            ></span>
            <span class="sr-only">{{ tooltip(p) }}</span>
          </button>
        }
      </div>
      @if (edits() === 0) {
        <p class="px-2 py-3 text-sm text-[var(--color-muted-foreground)]">
          Your answers will appear here as you go.
        </p>
      }
    </div>
  `,
})
export class EditHistoryPanel {
  readonly events = input.required<readonly RespondentCommand[]>()
  /** The row to highlight. Defaults to the newest visible row. */
  readonly current = input<number | undefined>(undefined)
  /** False on a finished response: rows show but do not restore. */
  readonly interactive = input(true)
  readonly jump = output<number>()

  private readonly list = viewChild<ElementRef<HTMLElement>>('list')

  protected readonly ROW = ROW
  protected readonly graph = computed(() => historyGraph(this.events(), (e) => !!toLabel(e)))
  private readonly userOf = computed(() => historyUsers(this.events()))
  protected readonly users = computed(() => [...new Set(this.userOf().values())])
  protected readonly several = computed(() => this.users().length > 1)
  protected readonly rows = computed<Row[]>(() =>
    this.graph().rows.map((r) => ({
      ...r,
      ...toLabel(r.event)!,
      seq: r.event.seq,
      user: this.userOf().get(r.event.seq)!,
    })),
  )
  protected readonly edits = computed(() => this.rows().filter((r) => r.edit).length)
  protected readonly gutter = computed(() => this.layout().lanes * LANE)
  // A hidden event (a jump, an expression result) highlights the row whose state it shows.
  protected readonly currentSeq = computed(() => {
    const current = this.current()
    return current === undefined ? this.rows()[0]?.seq : this.graph().shownSeq.get(current)
  })

  protected readonly ring = computed(() => {
    const seq = this.currentSeq()
    const { main, past } = this.layout()
    return main.find((p) => p.seq === seq) ?? past.find((p) => p.seq === seq)
  })

  /**
   * Where each point sits, and the lines between them. A past point sits one full row above
   * its parent, like a branch in git log, and may overlap later rows. A branch taller than the
   * rows above its fork extends past the top of the current timeline: the newest row moves
   * down to make room. Each chain gets a lane that no other chain uses at the same height.
   */
  protected readonly layout = computed(() => {
    const rows = this.rows()
    // Oldest first: a point's parent comes before it, and a chain before the chains off it.
    const chains: Chain[] = []
    const chainOf = new Map<number, Chain>()
    for (const r of rows.filter((r) => !r.current).reverse()) {
      const parent = chainOf.get(r.parent ?? -1)
      let chain = parent
      if (!chain || chain.points.at(-1)!.seq !== r.parent) {
        chain = { fork: r.parent ?? -1, points: [], lane: 0, reach: 0 }
        chains.push(chain)
      }
      chain.points.push(r)
      chainOf.set(r.seq, chain)
    }
    // Newest chain first, so the chains off a chain are measured before it.
    for (const c of [...chains].reverse()) {
      c.reach = c.points.length * ROW
      c.points.forEach((p, i) => {
        for (const sub of chains) {
          if (sub.fork === p.seq) c.reach = Math.max(c.reach, (i + 1) * ROW + sub.reach)
        }
      })
    }

    const at = new Map<number, { y: number; lane: number }>()
    const current = rows.filter((r) => r.current)
    // Room above the newest row for a branch that reaches past the top of the current timeline.
    const headroom = Math.max(
      0,
      ...current.map((r, i) => {
        const need = Math.max(0, ...chains.filter((c) => c.fork === r.seq).map((c) => c.reach))
        return need - i * ROW
      }),
    )
    const main = current.map((r, i) => {
      const y = headroom + i * ROW + ROW / 2
      at.set(r.seq, { y, lane: 0 })
      return { ...r, y }
    })
    const bottom = main.at(-1)?.y ?? -ROW / 2

    const taken: { lane: number; top: number; bottom: number }[] = []
    const past = chains.flatMap((c) => {
      const from = at.get(c.fork) ?? { y: bottom, lane: 0 }
      const top = from.y - c.points.length * ROW
      c.lane = from.lane + 1
      while (taken.some((t) => t.lane === c.lane && t.top < from.y && top < t.bottom)) c.lane++
      taken.push({ lane: c.lane, top, bottom: from.y })
      return c.points.map((r, i) => {
        const p = { ...r, y: from.y - (i + 1) * ROW }
        at.set(r.seq, { y: p.y, lane: c.lane })
        return p
      })
    })

    const lanes = Math.max(0, ...chains.map((c) => c.lane)) + 1
    // Lane 0, the current timeline, is the rightmost column; past timelines are to its left.
    const x = (lane: number) => (lanes - 1 - lane) * LANE + LANE / 2
    const place = <T extends { seq: number; y: number }>(p: T) => ({
      ...p,
      x: x(at.get(p.seq)!.lane),
    })
    const lines = [
      ...(main.length > 1 ? [{ past: false, d: `M${x(0)} ${main[0].y}V${main.at(-1)!.y}` }] : []),
      ...chains.flatMap((c) => {
        const from = at.get(c.fork) ?? { y: bottom, lane: 0 }
        const a = x(from.lane)
        const b = x(c.lane)
        const first = from.y - ROW
        const last = from.y - c.points.length * ROW
        return [
          { past: true, d: `M${a} ${from.y}C${a} ${first} ${b} ${from.y} ${b} ${first}` },
          ...(c.points.length > 1 ? [{ past: true, d: `M${b} ${first}V${last}` }] : []),
        ]
      }),
    ]
    return {
      main: main.map(place),
      past: past.map(place),
      lines,
      lanes,
      headroom,
      height: bottom + ROW / 2,
    }
  })

  constructor() {
    afterRenderEffect(() => {
      this.rows()
      const current = this.current()
      const el = this.list()?.nativeElement
      if (!el) return
      // Live: follow the newest row, at the top. Replay: keep the row being shown in view.
      if (current === undefined) el.scrollTop = 0
      else el.querySelector('[aria-current]')?.scrollIntoView?.({ block: 'nearest' })
    })
  }

  protected tooltip(row: Row) {
    const what = row.detail ? `${row.label}: ${row.detail}` : row.label
    const who = this.several() ? ` by ${row.user.label}` : ''
    return `#${row.seq} ${what}${who}, ${row.time} (overwritten)`
  }

  protected lineClass(past: boolean) {
    return past
      ? 'fill-none stroke-[var(--color-muted-foreground)] stroke-[1.5] [stroke-dasharray:2_3]'
      : 'fill-none stroke-[var(--color-primary)] stroke-[1.5]'
  }

  protected dotClass(p: Point) {
    return p.edit
      ? `${p.user.fill} stroke-[var(--color-card)] stroke-2`
      : `fill-[var(--color-card)] ${p.user.stroke} stroke-2`
  }

  protected rowClass(row: Row) {
    return cn(
      'flex h-full w-full items-center gap-2 rounded pr-2 text-left text-sm transition-colors',
      'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--color-primary)]',
      'enabled:hover:bg-[var(--color-muted)] disabled:cursor-default',
      row.seq === this.currentSeq() && 'bg-[var(--color-primary)]/10',
    )
  }
}

function toLabel(e: RespondentCommand): Label | undefined {
  const text = describeCommand(e)
  if (!text) return undefined
  return { ...text, time: new Date(e.at).toLocaleTimeString(), edit: e.command === 'ChangeAnswer' }
}
