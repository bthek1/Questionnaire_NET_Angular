import { ActivityPage, PAGE_SIZE } from './activity.page'
import { renderPage } from '@/testing/page'
import type { FormActivityDto } from '@/types'

const URL = `/forms/activity?limit=${PAGE_SIZE}`

function group(overrides: Partial<FormActivityDto> = {}): FormActivityDto {
  return {
    formId: 'f1',
    name: 'Ada',
    formTypeId: 't1',
    formTypeTitle: 'Mood Check',
    startedAt: '2026-01-01T00:00:00Z',
    submittedAt: null,
    lastAt: new Date().toISOString(),
    commandCount: 3,
    commands: [
      {
        seq: 2,
        command: 'ChangeAnswer',
        at: '2026-01-01T00:02:00Z',
        payload: { name: 'q1', title: 'Mood', value: true },
        visitor: null,
        mine: false,
      },
      {
        seq: 1,
        command: 'JumpTo',
        at: '2026-01-01T00:01:00Z',
        payload: { toSeq: 0 },
        visitor: null,
        mine: false,
      },
      {
        seq: 0,
        command: 'StartForm',
        at: '2026-01-01T00:00:00Z',
        payload: { data: {}, pageNo: 0, formHash: 'h' },
        visitor: null,
        mine: false,
      },
    ],
    ...overrides,
  }
}

const groups = (el: HTMLElement) => [...el.querySelectorAll('[data-testid=activity-group]')]
const events = (el: Element) =>
  [...el.querySelectorAll('[data-testid=activity-event]')].map((li) =>
    [...li.querySelectorAll('span.truncate')].map((s) => s.textContent!.trim()).join(': '),
  )

describe('ActivityPage', () => {
  it('shows a skeleton while loading', async () => {
    const { fixture, http } = await renderPage(ActivityPage)
    expect((fixture.nativeElement as HTMLElement).querySelector('app-skeleton')).not.toBeNull()
    http.match(() => true)
  })

  it('shows an error when the fetch fails', async () => {
    const page = await renderPage(ActivityPage)
    await page.respond('GET', URL, 500)
    expect(page.text()).toContain('The activity could not be loaded.')
  })

  it('shows an empty state without activity', async () => {
    const page = await renderPage(ActivityPage)
    await page.respond('GET', URL, [])
    expect(page.text()).toContain('No respondent activity yet.')
  })

  it('shows one card per form with status, count, visible events and links', async () => {
    const page = await renderPage(ActivityPage)
    await page.respond('GET', URL, [
      group(),
      group({
        formId: 'f2',
        name: '',
        submittedAt: '2026-01-02T00:00:00Z',
        commandCount: 1,
        commands: [],
      }),
    ])
    const el = page.fixture.nativeElement as HTMLElement
    const [first, second] = groups(el)

    expect(first.querySelector('h2')!.textContent!.trim()).toBe('Mood Check - Ada')
    expect(first.textContent).toContain('In progress')
    expect(first.textContent).toContain('3 events')
    expect(first.textContent).toContain('just now')
    // The jump has no row, like in the history panel.
    expect(events(first)).toEqual(['Mood: Yes', 'Start'])
    expect(page.button('Replay')[0].getAttribute('href')).toBe('/forms/f1/replay')
    expect(page.button('Results')[0].getAttribute('href')).toBe('/forms/f1/results')

    expect(second.querySelector('h2')!.textContent!.trim()).toBe('Mood Check')
    expect(second.textContent).toContain('Submitted')
    expect(second.textContent).toContain('1 event')
    expect(second.querySelector('[data-testid=activity-earlier]')!.textContent).toContain(
      '1 more in the replay',
    )
    expect(first.querySelector('[data-testid=activity-earlier]')).toBeNull()
  })

  it('names the browser, counts several, and says nothing for old events', async () => {
    const page = await renderPage(ActivityPage)
    const from = (formId: string, ...codes: (string | null)[]) => {
      const g = group({ formId })
      return { ...g, commands: g.commands.map((e, i) => ({ ...e, visitor: codes[i] ?? null })) }
    }
    await page.respond('GET', URL, [
      from('f1', '7f3a9c21', '7f3a9c21', '7f3a9c21'),
      from('f2', '7f3a9c21', '7f3a9c21', '00c0ffee'),
      from('f3'),
    ])
    const labels = groups(page.fixture.nativeElement).map((g) =>
      g.querySelector('[data-testid=activity-browser]')?.textContent!.trim(),
    )
    expect(labels).toEqual(['Browser 7f3a9c21', '2 browsers', undefined])
  })

  it('draws a timeline with the gap between visible events and a link to older ones', async () => {
    const page = await renderPage(ActivityPage)
    await page.respond('GET', URL, [group({ commandCount: 30 })])
    const card = groups(page.fixture.nativeElement)[0]
    const items = [...card.querySelectorAll('[data-testid=activity-event]')]

    expect(items.map((li) => li.getAttribute('data-command'))).toEqual([
      'ChangeAnswer',
      'StartForm',
    ])
    // The hidden jump does not split the gap: Start at 00:00, Mood at 00:02.
    expect(
      [...card.querySelectorAll('[data-testid=activity-gap]')].map((g) => g.textContent!.trim()),
    ).toEqual(['2m'])
    const earlier = card.querySelector<HTMLAnchorElement>('[data-testid=activity-earlier] a')!
    expect(earlier.textContent!.trim()).toBe('27 more in the replay')
    expect(earlier.getAttribute('href')).toBe('/forms/f1/replay')
  })

  it('loads more forms only when the page is full', async () => {
    const page = await renderPage(ActivityPage)
    const full = Array.from({ length: PAGE_SIZE }, (_, i) => group({ formId: `f${i}` }))
    await page.respond('GET', URL, full)

    page.button('Show more')[0].click()
    await page.settle()
    await page.respond('GET', `/forms/activity?limit=${PAGE_SIZE * 2}`, full.slice(0, 5))

    expect(groups(page.fixture.nativeElement)).toHaveLength(5)
    expect(page.text()).not.toContain('Show more')
  })

  it('refetches on Refresh', async () => {
    const page = await renderPage(ActivityPage)
    await page.respond('GET', URL, [])
    page.button('Refresh')[0].click()
    await page.settle()
    await page.respond('GET', URL, [group()])
    expect(groups(page.fixture.nativeElement)).toHaveLength(1)
  })
})
