import { provideHttpClient } from '@angular/common/http'
import { Component } from '@angular/core'
import { TestBed } from '@angular/core/testing'
import { convertToParamMap, provideRouter, Router } from '@angular/router'
import { RouterTestingHarness } from '@angular/router/testing'
import { Subject } from 'rxjs'
import type { Paged } from '@/types'
import { paged } from '@/testing/fixtures'
import { FORM_SORTS, pagedList, readListState, type ListRequest } from './paged-list'

const read = (query: Record<string, string>) => readListState(convertToParamMap(query), FORM_SORTS)
const empty = { page: 1, sort: '', search: '', status: '', type: '', filters: {} }

describe('readListState', () => {
  it('reads every part', () => {
    const type = '0b0e0000-0000-7000-8000-000000000001'
    const query = { page: '3', sort: 'name', search: 'a b', status: 'in_progress', type }
    expect(read(query)).toEqual({ ...query, page: 3, filters: {} })
  })

  it('reads the filters a list adds, and drops values that do not match', () => {
    const filters = { entity: /^(form|battery)$/, user: /^u\d$/ }
    const params = convertToParamMap({ entity: 'form', user: 'admin', other: 'x' })
    expect(readListState(params, FORM_SORTS, filters).filters).toEqual({ entity: 'form' })
  })

  it.each([
    [{}],
    [{ page: '0' }],
    [{ page: '-2' }],
    [{ page: '1.5' }],
    [{ page: 'x' }],
    [{ page: '1000001' }],
    [{ sort: 'shareToken' }],
    [{ status: 'done' }],
    [{ type: 'not-an-id' }],
  ])('reads %j as the default, so the API never answers 400 for an edited URL', (query) => {
    expect(read(query as Record<string, string>)).toEqual(empty)
  })
})

describe('pagedList', () => {
  let requests: { state: ListRequest; answer: Subject<Paged<string>> }[]

  @Component({ template: `{{ list.data()?.items }}` })
  class Page {
    list = pagedList<string>(
      (state) => {
        const answer = new Subject<Paged<string>>()
        requests.push({ state, answer })
        return answer
      },
      FORM_SORTS,
      'formTypeId',
      { entity: /^(form|battery)$/ },
    )
  }

  async function open(url: string) {
    requests = []
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideRouter([{ path: 'list', component: Page }])],
    })
    const harness = await RouterTestingHarness.create()
    const { list } = await harness.navigateByUrl(url, Page)
    const settle = async () => {
      for (let i = 0; i < 3; i++) {
        await new Promise((resolve) => setTimeout(resolve))
        TestBed.tick()
      }
    }
    const answer = async (page: Paged<string>) => {
      const { answer } = requests.at(-1)!
      answer.next(page)
      answer.complete()
      await settle()
    }
    await settle()
    return { list, answer, settle, router: TestBed.inject(Router) }
  }

  const states = () => requests.map((r) => r.state)

  it('asks for the page in the URL', async () => {
    const { list, answer } = await open('/list?page=2&status=submitted')
    expect(states()).toEqual([{ page: 2, status: 'submitted' }])
    expect(list.data()).toBeUndefined()
    await answer(paged(['z'], { total: 26, page: 2 }))
    expect(list.data()?.items).toEqual(['z'])
    expect(list.lastPage()).toBe(2)
    expect(list.filtered()).toBe(true)
  })

  it('sends the type under the name the endpoint uses', async () => {
    const id = '0b0e0000-0000-7000-8000-000000000001'
    await open(`/list?type=${id}`)
    expect(states()).toEqual([{ formTypeId: id }])
  })

  it('keeps the rows while the next page loads, and puts the page in the URL', async () => {
    const { list, answer, settle, router } = await open('/list')
    await answer(paged(['a'], { total: 60 }))
    list.update({ page: 2 })
    await settle()
    expect(list.loading()).toBe(true)
    expect(list.data()?.items).toEqual(['a'])
    expect(router.url).toBe('/list?page=2')
    // One request per change: the URL that update() writes must not cause another.
    expect(states()).toEqual([{}, { page: 2 }])
  })

  it('goes back to page 1 when the order or a filter changes', async () => {
    const { list, settle, router } = await open('/list?page=3')
    list.update({ sort: 'name' })
    await settle()
    expect(router.url).toBe('/list?sort=name')
    list.update({ page: 2 })
    list.update({ search: 'x' })
    list.clearFilters()
    await settle()
    expect(router.url).toBe('/list?sort=name')
    expect(states().at(-1)).toEqual({ sort: 'name' })
  })

  it('follows the URL, as after Back', async () => {
    const { list, settle, router } = await open('/list?page=2')
    await router.navigateByUrl('/list')
    await settle()
    expect(list.state().page).toBe(1)
    expect(states()).toEqual([{ page: 2 }, {}])
  })

  it('moves to the last page when the asked page no longer exists', async () => {
    const { list, answer, settle, router } = await open('/list?page=3')
    await answer(paged(['z'], { total: 51, page: 3 }))
    list.reload()
    await settle()
    await answer(paged([], { total: 50, page: 3 }))
    expect(list.data()?.items).toEqual(['z'])
    expect(states().at(-1)).toEqual({ page: 2 })
    expect(router.url).toBe('/list?page=2')
  })

  it('sends its own filters beside the rest, counts them as filters and clears them', async () => {
    const { list, settle, router } = await open('/list?entity=form&page=2')
    expect(states()).toEqual([{ page: 2, entity: 'form' }])
    expect(list.filtered()).toBe(true)
    list.update({ filters: { entity: 'battery' } })
    await settle()
    expect(router.url).toBe('/list?entity=battery')
    expect(states().at(-1)).toEqual({ entity: 'battery' })
    list.clearFilters()
    await settle()
    expect(router.url).toBe('/list')
    expect(list.filtered()).toBe(false)
    expect(states().at(-1)).toEqual({})
  })

  it('shows an empty list as page 1, without another request', async () => {
    const { list, answer } = await open('/list')
    await answer(paged([]))
    expect(list.data()?.items).toEqual([])
    expect(states()).toHaveLength(1)
  })
})
