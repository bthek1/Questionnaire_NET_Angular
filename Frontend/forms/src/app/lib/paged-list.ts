import { computed, effect, inject, linkedSignal, untracked } from '@angular/core'
import { rxResource, toSignal } from '@angular/core/rxjs-interop'
import { ActivatedRoute, Router, type ParamMap } from '@angular/router'
import type { Observable } from 'rxjs'
import { AuthService } from '@shared/api/auth.service'
import type { Paged } from '@/types'
import type { FormStatus } from './form-status'

export interface ListState {
  page: number
  /** A sort value of the API, such as `-createdAt`. Empty means its default, newest first. */
  sort: string
  search: string
  status: FormStatus | ''
  /** A form type or battery type id. */
  type: string
  /** Filters of one list only, by query name, such as `entity` on the change history. Empty ones are left out. */
  filters: Readonly<Record<string, string>>
}

/** The filters a list adds, by query name: a value that does not match reads as no filter. */
export type ListFilters = Readonly<Record<string, RegExp>>

const DEFAULTS: ListState = { page: 1, sort: '', search: '', status: '', type: '', filters: {} }
const STATUSES: readonly string[] = ['pending', 'in_progress', 'submitted'] satisfies FormStatus[]
// The API's limits. A value outside them would only answer 400.
const MAX_PAGE = 1_000_000
const MAX_SEARCH = 255
export const GUID = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i

export interface SortOption {
  value: string
  label: string
}

export const NEWEST_FIRST: SortOption = { value: '', label: 'Newest first' }
export const OLDEST_FIRST: SortOption = { value: 'createdAt', label: 'Oldest first' }

export const FORM_SORTS: readonly SortOption[] = [
  NEWEST_FIRST,
  OLDEST_FIRST,
  { value: '-submittedAt', label: 'Last submitted' },
  { value: 'name', label: 'Name, A to Z' },
  { value: 'typeTitle', label: 'Type, A to Z' },
]

export const BATTERY_SORTS: readonly SortOption[] = [
  NEWEST_FIRST,
  OLDEST_FIRST,
  { value: 'name', label: 'Name, A to Z' },
  { value: 'typeTitle', label: 'Type, A to Z' },
]

export const TYPE_SORTS: readonly SortOption[] = [
  NEWEST_FIRST,
  OLDEST_FIRST,
  { value: '-updatedAt', label: 'Last changed' },
  { value: 'title', label: 'Title, A to Z' },
]

/** The state in a URL. Anything that is not valid reads as its default. */
export function readListState(
  params: ParamMap,
  sorts: readonly SortOption[],
  filters: ListFilters = {},
): ListState {
  const get = (name: string) => params.get(name) ?? ''
  const page = Number(get('page'))
  const status = get('status')
  return {
    filters: Object.fromEntries(
      Object.entries(filters).flatMap(([name, valid]) =>
        valid.test(get(name)) ? [[name, get(name)]] : [],
      ),
    ),
    page: Number.isInteger(page) && page >= 1 && page <= MAX_PAGE ? page : 1,
    sort: sorts.some((s) => s.value === get('sort')) ? get('sort') : '',
    search: get('search').slice(0, MAX_SEARCH),
    status: STATUSES.includes(status) ? (status as FormStatus) : '',
    type: GUID.test(get('type')) ? get('type') : '',
  }
}

const sameFilters = (a: ListState['filters'], b: ListState['filters']) =>
  Object.keys(a).length === Object.keys(b).length && Object.keys(a).every((k) => a[k] === b[k])

const sameState = (a: ListState, b: ListState) =>
  a.page === b.page &&
  a.sort === b.sort &&
  a.search === b.search &&
  a.status === b.status &&
  a.type === b.type &&
  sameFilters(a.filters, b.filters)

/** The parts of the state that differ from the default, for the URL or the API. Filters sit beside the rest. */
export function changedParams(state: ListState): Record<string, string | number> {
  const { filters, ...rest } = state
  return {
    ...Object.fromEntries(
      Object.entries(rest).filter(([key, value]) => value !== DEFAULTS[key as keyof ListState]),
    ),
    ...Object.fromEntries(Object.entries(filters).filter(([, value]) => value)),
  }
}

/** The query of a list endpoint: the state, with `type` under the name that endpoint uses. */
export type ListRequest = Partial<Omit<ListState, 'type' | 'filters'>> & {
  formTypeId?: string
  batteryTypeId?: string
  [filter: string]: string | number | undefined
}

/**
 * One page of a list whose page, order and filters live in the URL, so reload, Back and a
 * copied link keep them. Call it in an injection context. `typeParam` turns on the type filter.
 */
export function pagedList<T>(
  fetch: (request: ListRequest) => Observable<Paged<T>>,
  sorts: readonly SortOption[],
  typeParam?: 'formTypeId' | 'batteryTypeId',
  filters: ListFilters = {},
) {
  const route = inject(ActivatedRoute)
  const router = inject(Router)
  const params = toSignal(route.queryParamMap, { initialValue: route.snapshot.queryParamMap })
  const state = linkedSignal<ListState>(() => readListState(params(), sorts, filters), {
    equal: sameState,
  })
  // The API answers each session differently, and signing out can stay on the same page.
  const user = inject(AuthService).user
  const userId = computed(() => user()?.id)
  const resource = rxResource({
    params: () => ({ state: state(), userId: userId() }),
    stream: ({ params }) => fetch(request(params.state)),
  })

  function request(current: ListState): ListRequest {
    const { type, ...rest } = changedParams(current)
    return type && typeParam ? { ...rest, [typeParam]: type } : rest
  }

  const lastPage = (p: Paged<T>) => Math.max(1, Math.ceil(p.total / p.pageSize))
  const loaded = computed(() => {
    const value = resource.hasValue() ? resource.value() : undefined
    return value && value.page <= lastPage(value) ? value : undefined
  })
  // The resource drops its value when the state changes. Keeping the last page on screen
  // avoids a flash of skeletons on each page turn. Rows of another session never stay.
  const data = linkedSignal<
    { value: Paged<T> | undefined; userId: string | undefined },
    Paged<T> | undefined
  >({
    source: () => ({ value: loaded(), userId: userId() }),
    computation: ({ value, userId }, previous) =>
      value ?? (previous?.source.userId === userId ? previous?.value : undefined),
  })

  /** Changes part of the state. Anything but a page turn goes back to page 1. */
  function update(patch: Partial<ListState>, replaceUrl = false) {
    state.update((s) => ({ ...s, page: 1, ...patch }))
    void router.navigate([], { relativeTo: route, queryParams: changedParams(state()), replaceUrl })
  }

  // Deleting the last row of the last page, or an old link, asks for a page past the end.
  effect(() => {
    const value = resource.hasValue() ? resource.value() : undefined
    if (value && value.page > lastPage(value)) {
      untracked(() => update({ page: lastPage(value) }, true))
    }
  })

  return {
    sorts,
    state: state.asReadonly(),
    data: data.asReadonly(),
    loading: resource.isLoading,
    error: resource.error,
    /** The user narrowed the list, so an empty page does not mean there is nothing. */
    filtered: computed(
      () => !!(state().search || state().status || Object.keys(state().filters).length),
    ),
    lastPage: computed(() => {
      const value = data()
      return value ? lastPage(value) : 1
    }),
    update,
    clearFilters: () => update({ search: '', status: '', filters: {} }),
    reload: () => resource.reload(),
  }
}

export type PagedList = ReturnType<typeof pagedList<unknown>>
