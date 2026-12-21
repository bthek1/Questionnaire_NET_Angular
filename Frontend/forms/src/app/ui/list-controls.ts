import { Component, DestroyRef, inject, input } from '@angular/core'
import { FORM_STATUS_LABEL, type FormStatus } from '@/lib/form-status'
import type { PagedList } from '@/lib/paged-list'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'

const SEARCH_DELAY_MS = 300

/** Search, status and order controls above a `pagedList`. */
@Component({
  selector: 'app-list-controls',
  host: { class: 'block' },
  imports: [FORM_FIELDS],
  template: `
    <div class="flex flex-col gap-2 sm:flex-row sm:items-center" role="search">
      <input
        appInput
        class="sm:max-w-xs"
        type="search"
        maxlength="255"
        [attr.aria-label]="searchLabel()"
        [placeholder]="searchLabel()"
        [value]="list().state().search"
        (input)="onSearch($event)"
      />
      <div class="flex gap-2 sm:ml-auto">
        @if (statuses(); as labels) {
          <select aria-label="Status" [class]="select" (change)="onStatus($event)">
            @let status = list().state().status;
            <option value="" [selected]="!status">Any status</option>
            @for (s of statusValues; track s) {
              <option [value]="s" [selected]="s === status">{{ labels[s] }}</option>
            }
          </select>
        }
        <select aria-label="Order" [class]="select" (change)="onSort($event)">
          @for (s of list().sorts; track s.value) {
            <option [value]="s.value" [selected]="s.value === list().state().sort">
              {{ s.label }}
            </option>
          }
        </select>
      </div>
    </div>
  `,
})
export class ListControls {
  readonly list = input.required<PagedList>()
  readonly searchLabel = input.required<string>()
  /** Labels of the status filter; null hides it. */
  readonly statuses = input<Record<FormStatus, string> | null>(FORM_STATUS_LABEL)
  protected readonly statusValues = Object.keys(FORM_STATUS_LABEL) as FormStatus[]
  protected readonly select =
    'h-9 min-w-0 flex-1 rounded border border-[var(--color-border)] bg-[var(--color-background)] px-2 text-sm shadow-sm focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-[var(--color-primary)] sm:flex-none'
  private timer?: ReturnType<typeof setTimeout>

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.timer))
  }

  protected onSearch(event: Event) {
    const value = (event.target as HTMLInputElement).value
    clearTimeout(this.timer)
    // Replaces the URL, so Back leaves the list instead of removing one letter at a time.
    this.timer = setTimeout(() => this.list().update({ search: value }, true), SEARCH_DELAY_MS)
  }

  protected onStatus(event: Event) {
    this.list().update({ status: (event.target as HTMLSelectElement).value as FormStatus | '' })
  }

  protected onSort(event: Event) {
    this.list().update({ sort: (event.target as HTMLSelectElement).value })
  }
}

/** "26 to 50 of 61" with Previous and Next, below a `pagedList`. */
@Component({
  selector: 'app-pager',
  host: { class: 'block' },
  imports: [ButtonDirective],
  template: `
    @if (list().data(); as page) {
      @if (page.total > 0) {
        <nav
          aria-label="Pages"
          class="flex items-center justify-between gap-2 text-sm text-[var(--color-muted-foreground)]"
        >
          <span data-testid="page-range" role="status">
            {{ (page.page - 1) * page.pageSize + 1 }} to
            {{ (page.page - 1) * page.pageSize + page.items.length }} of {{ page.total }}
          </span>
          @if (list().lastPage() > 1) {
            <div class="flex gap-2">
              <button
                appButton
                size="sm"
                variant="outline"
                type="button"
                [disabled]="page.page <= 1"
                (click)="list().update({ page: page.page - 1 })"
              >
                Previous
              </button>
              <button
                appButton
                size="sm"
                variant="outline"
                type="button"
                [disabled]="page.page >= list().lastPage()"
                (click)="list().update({ page: page.page + 1 })"
              >
                Next
              </button>
            </div>
          }
        </nav>
      }
    }
  `,
})
export class Pager {
  readonly list = input.required<PagedList>()
}

/** Shown instead of the rows when the filters match nothing. */
@Component({
  selector: 'app-no-matches',
  host: { class: 'block' },
  imports: [ButtonDirective],
  template: `
    <div
      class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
    >
      <p class="mb-4">Nothing matches these filters.</p>
      <button appButton variant="outline" type="button" (click)="list().clearFilters()">
        Clear filters
      </button>
    </div>
  `,
})
export class NoMatches {
  readonly list = input.required<PagedList>()
}

/** Shown when the list could not be loaded. */
@Component({
  selector: 'app-list-error',
  host: { class: 'block' },
  imports: [ButtonDirective],
  template: `
    <div class="rounded-lg border border-dashed p-12 text-center">
      <p role="alert" class="mb-4 text-red-600">Could not load the {{ what() }}.</p>
      <button appButton variant="outline" type="button" (click)="list().reload()">Try again</button>
    </div>
  `,
})
export class ListError {
  readonly list = input.required<PagedList>()
  readonly what = input.required<string>()
}

export const LIST_CONTROLS = [ListControls, Pager, NoMatches, ListError] as const
