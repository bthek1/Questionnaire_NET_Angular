import { Component, computed, inject } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { CommandLogService } from '@/api/command-log.service'
import { TenantService } from '@/api/tenant.service'
import {
  changeLines,
  describeEntry,
  ENTITY_LABEL,
  entityLink,
  HISTORY_FILTERS,
  HISTORY_SORTS,
  type AuditEntity,
} from '@/lib/command-log'
import { localDateTime, relativeTime } from '@/lib/format'
import { pagedList } from '@/lib/paged-list'
import { ButtonDirective } from '@shared/ui/button'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { Skeleton } from '@/ui/skeleton'

/** Who changed which form type, battery type, form or battery, and when (issue #26). */
@Component({
  imports: [RouterLink, ButtonDirective, LIST_CONTROLS, Skeleton],
  template: `
    <div class="space-y-6">
      <div>
        <h1 class="text-2xl font-semibold">Change history</h1>
        <p class="text-sm text-[var(--color-muted-foreground)]">
          Edits by the users of your organisation. Answers are never shown here.
        </p>
      </div>

      <div class="space-y-2">
        <app-list-controls [list]="log" searchLabel="Search by name" [statuses]="null" />
        <div class="flex gap-2">
          <select aria-label="Kind" [class]="select" (change)="onFilter('entity', $event)">
            <option value="" [selected]="!filters().entity">Any kind</option>
            @for (e of entities; track e) {
              <option [value]="e" [selected]="e === filters().entity">
                {{ entityLabel[e] }}
              </option>
            }
          </select>
          <select aria-label="User" [class]="select" (change)="onFilter('userId', $event)">
            <option value="" [selected]="!filters().userId">Anyone</option>
            @for (u of users(); track u.id) {
              <option [value]="u.id" [selected]="u.id === filters().userId">{{ u.email }}</option>
            }
          </select>
        </div>
        @if (filters().entityId) {
          <div
            data-testid="history-one-row"
            class="flex items-center justify-between gap-2 rounded border bg-[var(--color-muted)] px-3 py-2 text-sm"
          >
            <span>The history of one row.</span>
            <button
              appButton
              size="sm"
              variant="outline"
              type="button"
              (click)="filter('entityId', '')"
            >
              Show all
            </button>
          </div>
        }
      </div>

      @let page = log.data();
      @if (log.error()) {
        <app-list-error [list]="log" what="change history" />
      } @else if (!page) {
        <app-skeleton />
      } @else if (page.items.length === 0 && log.filtered()) {
        <app-no-matches [list]="log" />
      } @else if (page.items.length === 0) {
        <div
          class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
        >
          <p>No changes yet.</p>
          <p class="mt-1 text-sm">
            Each edit of a form type, battery type, form or battery appears here.
          </p>
        </div>
      } @else {
        <ul
          class="divide-y divide-[var(--color-border)] overflow-hidden rounded-lg border border-[var(--color-border)]"
          [attr.aria-busy]="log.loading()"
        >
          @for (entry of page.items; track entry.id) {
            <li data-testid="history-entry" class="space-y-2 bg-[var(--color-card)] px-4 py-3">
              <div class="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
                <p class="min-w-0">
                  <span class="text-[var(--color-muted-foreground)]">{{
                    describeEntry(entry)
                  }}</span>
                  {{ ' ' }}
                  @if (entityLink(entry); as link) {
                    <a class="font-medium underline-offset-2 hover:underline" [routerLink]="link">{{
                      entry.label || '(no name)'
                    }}</a>
                  } @else {
                    <span class="font-medium">{{ entry.label || '(no name)' }}</span>
                  }
                </p>
                <time
                  class="shrink-0 text-xs text-[var(--color-muted-foreground)]"
                  [attr.datetime]="entry.at"
                  [title]="localDateTime(entry.at)"
                  >{{ relativeTime(entry.at) }}</time
                >
              </div>
              <p class="text-xs text-[var(--color-muted-foreground)]" data-testid="history-user">
                by {{ who(entry.userId) }}
              </p>
              @if (changeLines(entry); as lines) {
                @if (lines.length > 0) {
                  <dl class="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm">
                    @for (line of lines; track line.field) {
                      <dt class="text-[var(--color-muted-foreground)]">{{ line.label }}</dt>
                      <dd class="min-w-0 break-words" data-testid="history-change">
                        @if (line.from) {
                          <span class="text-[var(--color-muted-foreground)] line-through">{{
                            line.from
                          }}</span>
                          <span aria-label="to"> &rarr; </span>
                        }
                        <span>{{ line.to }}</span>
                      </dd>
                    }
                  </dl>
                }
              }
            </li>
          }
        </ul>
        <app-pager [list]="log" />
      }
    </div>
  `,
})
export class HistoryPage {
  private api = inject(CommandLogService)
  private tenants = inject(TenantService)
  protected readonly log = pagedList(
    (query) => this.api.list(query),
    HISTORY_SORTS,
    undefined,
    HISTORY_FILTERS,
  )
  protected readonly filters = computed(() => this.log.state().filters)
  private readonly tenant = rxResource({ stream: () => this.tenants.get() })
  protected readonly users = computed(() =>
    this.tenant.hasValue() ? this.tenant.value().users : [],
  )
  private readonly emails = computed(() => new Map(this.users().map((u) => [u.id, u.email])))

  protected readonly entities = Object.keys(ENTITY_LABEL) as AuditEntity[]
  protected readonly entityLabel = ENTITY_LABEL
  protected readonly describeEntry = describeEntry
  protected readonly entityLink = entityLink
  protected readonly changeLines = changeLines
  protected readonly localDateTime = localDateTime
  protected readonly relativeTime = relativeTime
  protected readonly select =
    'h-9 min-w-0 flex-1 rounded border border-[var(--color-border)] bg-[var(--color-background)] px-2 text-sm shadow-sm focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-[var(--color-primary)] sm:flex-none'

  /** A user who left the organisation is no longer in its list. Until the list loads, "...". */
  protected who(userId: string): string {
    if (!this.tenant.hasValue()) return this.tenant.error() ? 'an unknown user' : '...'
    return this.emails().get(userId) ?? 'a former user'
  }

  protected onFilter(name: 'entity' | 'userId', event: Event) {
    this.filter(name, (event.target as HTMLSelectElement).value)
  }

  protected filter(name: 'entity' | 'entityId' | 'userId', value: string) {
    const rest = Object.fromEntries(Object.entries(this.filters()).filter(([key]) => key !== name))
    this.log.update({ filters: value ? { ...rest, [name]: value } : rest })
  }
}
