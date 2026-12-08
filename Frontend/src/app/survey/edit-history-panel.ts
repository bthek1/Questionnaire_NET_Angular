import {
  Component,
  ElementRef,
  afterRenderEffect,
  computed,
  input,
  output,
  viewChild,
} from '@angular/core'
import { formatValue, type FormEvent } from '@/lib/form-events'
import { cn } from '@/lib/utils'

interface Row {
  seq: number
  label: string
  detail: string
  time: string
  /** An answer change, as opposed to navigation. */
  edit: boolean
}

/**
 * The event log as a clickable list, newest first. A click asks to restore the state after
 * that event. The row being shown cannot be clicked, so it never records a no-op jump.
 */
@Component({
  selector: 'app-edit-history-panel',
  template: `
    <div class="flex items-center justify-between border-b px-3 py-2">
      <h2 class="text-sm font-semibold">History</h2>
      <span class="text-xs text-[var(--color-muted-foreground)]"
        >{{ edits() }} {{ edits() === 1 ? 'edit' : 'edits' }}</span
      >
    </div>
    <ol #list class="max-h-[60vh] overflow-y-auto p-2 lg:max-h-[calc(100vh-10rem)]">
      @for (row of rows(); track row.seq) {
        <li>
          <button
            type="button"
            data-testid="history-row"
            [attr.aria-current]="row.seq === currentSeq() ? 'step' : null"
            [disabled]="!interactive() || row.seq === currentSeq()"
            [class]="rowClass(row.seq)"
            (click)="jump.emit(row.seq)"
          >
            <span class="w-7 shrink-0 text-xs tabular-nums opacity-70">#{{ row.seq }}</span>
            <span class="min-w-0 flex-1">
              <span class="block truncate font-medium">{{ row.label }}</span>
              @if (row.detail) {
                <span class="block truncate text-xs opacity-80">{{ row.detail }}</span>
              }
            </span>
            <span class="shrink-0 text-xs tabular-nums opacity-70">{{ row.time }}</span>
          </button>
        </li>
      }
      @if (edits() === 0) {
        <li class="px-2 py-3 text-sm text-[var(--color-muted-foreground)]">
          Your answers will appear here as you go.
        </li>
      }
    </ol>
  `,
})
export class EditHistoryPanel {
  readonly events = input.required<readonly FormEvent[]>()
  /** The row to highlight. Defaults to the newest visible row. */
  readonly current = input<number | undefined>(undefined)
  /** False on a finished response: rows show but do not restore. */
  readonly interactive = input(true)
  readonly jump = output<number>()

  private readonly list = viewChild<ElementRef<HTMLElement>>('list')

  protected readonly rows = computed(() => this.events().flatMap((e) => toRow(e) ?? []).reverse())
  protected readonly edits = computed(() => this.rows().filter((r) => r.edit).length)
  protected readonly currentSeq = computed(() => this.current() ?? this.rows()[0]?.seq)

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

  protected rowClass(seq: number) {
    return cn(
      'flex w-full items-start gap-2 rounded px-2 py-1.5 text-left text-sm transition-colors',
      'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--color-primary)]',
      'enabled:hover:bg-[var(--color-muted)] disabled:cursor-default',
      seq === this.currentSeq() &&
        'bg-[var(--color-primary)] text-[var(--color-primary-foreground)] enabled:hover:bg-[var(--color-primary)]',
    )
  }
}

function toRow(e: FormEvent): Row | undefined {
  const time = new Date(e.at).toLocaleTimeString()
  switch (e.type) {
    case 'started':
      return { seq: e.seq, label: 'Start', detail: '', time, edit: false }
    case 'value_changed':
      // Expression results change with every answer they read; listing them is noise.
      if (e.payload.derived) return undefined
      return {
        seq: e.seq,
        label: e.payload.title || e.payload.name,
        detail: formatValue(e.payload.value),
        time,
        edit: true,
      }
    case 'page_changed':
      return { seq: e.seq, label: `Page ${e.payload.pageNo + 1}`, detail: '', time, edit: false }
    case 'jumped':
      return { seq: e.seq, label: `Back to #${e.payload.toSeq}`, detail: '', time, edit: false }
    case 'completed':
      return { seq: e.seq, label: 'Completed', detail: '', time, edit: false }
    case 'opened':
      return { seq: e.seq, label: 'Opened again', detail: '', time, edit: false }
    case 'closed':
      return { seq: e.seq, label: 'Closed', detail: '', time, edit: false }
  }
}
