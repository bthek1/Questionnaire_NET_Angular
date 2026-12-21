import { signal } from '@angular/core'
import { TestBed } from '@angular/core/testing'
import { FORM_SORTS, type ListState, type PagedList } from '@/lib/paged-list'
import { paged } from '@/testing/fixtures'
import { ListControls, Pager } from './list-controls'

function fakeList(state: Partial<ListState> = {}, page = paged<unknown>([])) {
  const full: ListState = {
    page: 1,
    sort: '',
    search: '',
    status: '',
    type: '',
    filters: {},
    ...state,
  }
  return {
    sorts: FORM_SORTS,
    state: signal(full),
    data: signal(page),
    lastPage: signal(Math.ceil(page.total / page.pageSize)),
    update: vi.fn<(patch: Partial<ListState>) => void>(),
  } as unknown as PagedList & { update: ReturnType<typeof vi.fn> }
}

describe('ListControls', () => {
  function render(list: PagedList, statuses?: null) {
    const fixture = TestBed.createComponent(ListControls)
    fixture.componentRef.setInput('list', list)
    fixture.componentRef.setInput('searchLabel', 'Search')
    if (statuses === null) fixture.componentRef.setInput('statuses', null)
    fixture.detectChanges()
    const root = fixture.nativeElement as HTMLElement
    const change = (selector: string, value: string, event: string) => {
      const el = root.querySelector<HTMLInputElement>(selector)!
      el.value = value
      el.dispatchEvent(new Event(event))
    }
    return { fixture, root, change }
  }

  it('shows the state', () => {
    const { root } = render(fakeList({ search: 'abc', status: 'in_progress', sort: 'name' }))
    expect(root.querySelector('input')!.value).toBe('abc')
    expect([...root.querySelectorAll('select')].map((s) => s.value)).toEqual([
      'in_progress',
      'name',
    ])
  })

  it('changes the status and the order', () => {
    const list = fakeList()
    const { change } = render(list)
    change('select[aria-label=Status]', 'submitted', 'change')
    change('select[aria-label=Order]', 'typeTitle', 'change')
    expect(list.update.mock.calls).toEqual([[{ status: 'submitted' }], [{ sort: 'typeTitle' }]])
  })

  it('hides the status where there is none', () => {
    const { root } = render(fakeList(), null)
    expect(root.querySelectorAll('select')).toHaveLength(1)
  })

  it('searches once typing stops, and never after it is destroyed', () => {
    vi.useFakeTimers()
    try {
      const list = fakeList()
      const { change, fixture } = render(list)
      change('input', 'a', 'input')
      vi.advanceTimersByTime(200)
      change('input', 'ab', 'input')
      vi.advanceTimersByTime(299)
      expect(list.update).not.toHaveBeenCalled()
      vi.advanceTimersByTime(1)
      expect(list.update.mock.calls).toEqual([[{ search: 'ab' }, true]])
      change('input', 'abc', 'input')
      fixture.destroy()
      vi.runAllTimers()
      expect(list.update).toHaveBeenCalledTimes(1)
    } finally {
      vi.useRealTimers()
    }
  })
})

describe('Pager', () => {
  function render(list: PagedList) {
    const fixture = TestBed.createComponent(Pager)
    fixture.componentRef.setInput('list', list)
    fixture.detectChanges()
    const root = fixture.nativeElement as HTMLElement
    return {
      range: root
        .querySelector('[data-testid=page-range]')
        ?.textContent?.trim()
        .replace(/\s+/g, ' '),
      buttons: [...root.querySelectorAll('button')],
    }
  }

  it('names the rows and turns the page', () => {
    const list = fakeList({}, paged<unknown>(Array(25).fill(0), { total: 61, page: 2 }))
    const { range, buttons } = render(list)
    expect(range).toBe('26 to 50 of 61')
    buttons.forEach((b) => b.click())
    expect(list.update.mock.calls).toEqual([[{ page: 1 }], [{ page: 3 }]])
  })

  it.each([
    { page: 1, disabled: [true, false] },
    { page: 3, disabled: [false, true] },
  ])('stops at the ends (page $page)', ({ page, disabled }) => {
    const { buttons } = render(fakeList({}, paged<unknown>([0], { total: 61, page })))
    expect(buttons.map((b) => b.disabled)).toEqual(disabled)
  })

  it('has no buttons for a single page and nothing for an empty list', () => {
    expect(render(fakeList({}, paged<unknown>([0, 0])))).toEqual({
      range: '1 to 2 of 2',
      buttons: [],
    })
    expect(render(fakeList()).range).toBeUndefined()
  })
})
