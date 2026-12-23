import { Component, computed, inject, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { FormsService, type FormActivity } from '@/api/forms.service'
import { localDateTime, relativeTime, shortDuration } from '@/lib/format'
import { browserCodes, describeCommand, type CommandName } from '@/lib/respondent-commands'
import { FORM_STATUS_LABEL, formStatus } from '@/lib/form-status'
import { ButtonDirective } from '@shared/ui/button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'

export const PAGE_SIZE = 20

const DOT_CLASS: Record<CommandName, string> = {
  StartForm: 'bg-sky-500',
  ChangeAnswer: 'bg-[var(--color-primary)]',
  ChangePage: 'bg-slate-400',
  JumpTo: 'bg-slate-400',
  CompleteForm: 'bg-green-600',
  OpenForm: 'bg-amber-500',
  CloseForm: 'bg-slate-300',
}

/** The owner's recent respondent activity, one card per form, newest first. */
@Component({
  imports: [RouterLink, ButtonDirective, Skeleton, StatusBadge],
  template: `
    <div class="space-y-6">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 class="text-2xl font-semibold">Activity</h1>
          <p class="text-sm text-[var(--color-muted-foreground)]">
            Recent respondent interactions, grouped by form.
          </p>
        </div>
        <button
          appButton
          variant="outline"
          size="sm"
          type="button"
          [disabled]="activity.isLoading()"
          (click)="activity.reload()"
        >
          Refresh
        </button>
      </div>

      @if (activity.isLoading() && !activity.hasValue()) {
        <app-skeleton />
      } @else if (activity.error()) {
        <p class="text-red-600">The activity could not be loaded.</p>
      } @else if (groups().length === 0) {
        <div
          class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
        >
          <p>No respondent activity yet.</p>
          <p class="mt-1 text-sm">Forms appear here once someone opens their take link.</p>
        </div>
      } @else {
        <div class="space-y-4">
          @for (group of groups(); track group.formId) {
            @let status = formStatus(group);
            <article
              data-testid="activity-group"
              class="overflow-hidden rounded-lg border bg-[var(--color-card)]"
            >
              <header class="flex flex-wrap items-center gap-x-3 gap-y-2 border-b px-4 py-3">
                <div class="w-full min-w-0 sm:w-auto sm:flex-1">
                  <h2 class="truncate font-medium">
                    {{ group.formTypeTitle }}{{ group.name ? ' - ' + group.name : '' }}
                  </h2>
                  <p
                    class="flex gap-2 whitespace-nowrap text-xs text-[var(--color-muted-foreground)]"
                  >
                    <time [attr.datetime]="group.lastAt" [title]="localDateTime(group.lastAt)">{{
                      relativeTime(group.lastAt)
                    }}</time>
                    <span aria-hidden="true">|</span>
                    <span
                      >{{ group.commandCount }} event{{ group.commandCount === 1 ? '' : 's' }}</span
                    >
                    @if (browsers(group); as label) {
                      <span aria-hidden="true">|</span>
                      <span
                        data-testid="activity-browser"
                        title="The browser that sent the events below"
                        >{{ label }}</span
                      >
                    }
                  </p>
                </div>
                <app-status-badge [status]="status">{{ statusLabel[status] }}</app-status-badge>
                <div class="ml-auto flex gap-2 sm:ml-0">
                  <a
                    appButton
                    size="sm"
                    variant="outline"
                    [routerLink]="['/forms', group.formId, 'replay']"
                    >Replay</a
                  >
                  <a
                    appButton
                    size="sm"
                    variant="outline"
                    [routerLink]="['/forms', group.formId, 'results']"
                    >Results</a
                  >
                </div>
              </header>
              <!-- row-reverse keeps the newest event at the right and scrolled into view
                   without script; DOM order stays newest first, as the API sends it. -->
              <ol
                data-testid="activity-timeline"
                aria-label="Events, newest first"
                class="flex flex-row-reverse overflow-x-auto px-2 pb-3 pt-4 text-sm"
              >
                @for (row of rows(group); track row.seq; let first = $first, last = $last) {
                  <li
                    data-testid="activity-event"
                    [attr.data-command]="row.command"
                    class="relative flex min-w-36 flex-1 shrink-0 flex-col items-center px-2 text-center"
                  >
                    <span
                      aria-hidden="true"
                      class="absolute top-[5px] h-px bg-[var(--color-border)]"
                      [class]="lineClass(first, last && !hasEarlier(group))"
                    ></span>
                    @if (row.gap) {
                      <span
                        data-testid="activity-gap"
                        class="absolute -top-3.5 left-0 -translate-x-1/2 rounded bg-[var(--color-card)] px-1 text-[10px] tabular-nums text-[var(--color-muted-foreground)]"
                        [title]="row.gap + ' after the previous event'"
                        >{{ row.gap }}</span
                      >
                    }
                    <span
                      aria-hidden="true"
                      class="relative size-[11px] rounded-full ring-4 ring-[var(--color-card)]"
                      [class]="dotClass[row.command]"
                    ></span>
                    <time
                      class="mt-2 text-xs tabular-nums text-[var(--color-muted-foreground)]"
                      [attr.datetime]="row.at"
                      [title]="localDateTime(row.at)"
                      >{{ row.time }}</time
                    >
                    <span class="w-full truncate font-medium" [title]="row.text">{{
                      row.label
                    }}</span>
                    @if (row.detail) {
                      <span
                        class="w-full truncate text-xs text-[var(--color-muted-foreground)]"
                        [title]="row.text"
                        >{{ row.detail }}</span
                      >
                    }
                  </li>
                }
                @if (hasEarlier(group)) {
                  <li
                    data-testid="activity-earlier"
                    class="relative flex w-28 shrink-0 flex-col items-center px-2 text-center"
                  >
                    <span
                      aria-hidden="true"
                      class="absolute left-1/2 right-0 top-[5px] border-t border-dashed border-[var(--color-border)]"
                    ></span>
                    <span
                      aria-hidden="true"
                      class="relative size-[11px] rounded-full border border-dashed border-[var(--color-muted-foreground)] bg-[var(--color-card)]"
                    ></span>
                    <a
                      class="mt-2 text-xs text-[var(--color-muted-foreground)] underline-offset-2 hover:underline"
                      [routerLink]="['/forms', group.formId, 'replay']"
                      >{{ group.commandCount - group.commands.length }} more in the replay</a
                    >
                  </li>
                }
              </ol>
            </article>
          }
        </div>
        @if (groups().length === limit()) {
          <div class="flex justify-center">
            <button
              appButton
              variant="outline"
              type="button"
              [disabled]="activity.isLoading()"
              (click)="limit.set(limit() + PAGE_SIZE)"
            >
              Show more
            </button>
          </div>
        }
      }
    </div>
  `,
})
export class ActivityPage {
  private forms = inject(FormsService)

  protected readonly PAGE_SIZE = PAGE_SIZE
  protected readonly statusLabel = FORM_STATUS_LABEL
  protected readonly formStatus = formStatus
  protected readonly localDateTime = localDateTime
  protected readonly relativeTime = relativeTime
  protected readonly dotClass = DOT_CLASS

  protected readonly limit = signal(PAGE_SIZE)
  protected readonly activity = rxResource({
    params: () => this.limit(),
    stream: ({ params }) => this.forms.activity(params),
  })
  // Keep the cards on screen while "Show more" or Refresh loads.
  protected readonly groups = computed(() =>
    this.activity.hasValue() ? this.activity.value() : [],
  )

  protected hasEarlier(group: FormActivity) {
    return group.commandCount > group.commands.length
  }

  protected browsers(group: FormActivity) {
    const codes = browserCodes(group.commands)
    return codes.length > 1 ? `${codes.length} browsers` : codes[0] && `Browser ${codes[0]}`
  }

  /** The line through a dot reaches only toward its neighbours: older left, newer right. */
  protected lineClass(newest: boolean, oldest: boolean) {
    if (newest && oldest) return 'hidden'
    if (newest) return 'left-0 right-1/2'
    return oldest ? 'left-1/2 right-0' : 'left-0 right-0'
  }

  /** Visible events, newest first, each with the time since the one before it. */
  protected rows(group: FormActivity) {
    const visible = group.commands.flatMap((e) => {
      const text = describeCommand(e)
      return text ? [{ event: e, ...text }] : []
    })
    const today = new Date().toDateString()
    return visible.map(({ event: e, label, detail }, i) => {
      const time = new Date(e.at)
      const older = visible[i + 1]?.event
      return {
        seq: e.seq,
        command: e.command,
        at: e.at,
        label,
        detail,
        text: detail ? `${label}: ${detail}` : label,
        gap: older ? shortDuration(time.getTime() - new Date(older.at).getTime()) : '',
        time:
          time.toDateString() === today
            ? time.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })
            : time.toLocaleDateString([], { month: 'short', day: 'numeric' }),
      }
    })
  }
}
