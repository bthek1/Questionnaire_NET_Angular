import type { Form } from '@/types'
import { FormsListPage } from './list.page'
import { makeInstance, makeType, paged } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const typeA = makeType({ id: 'tA', title: 'Alpha Survey' })
const typeB = makeType({ id: 'tB', title: 'Beta Survey', formJson: { pages: [] } })
const pending = makeInstance({ id: 'i1', name: 'First run', formTypeId: 'tA', formType: typeA })
const submitted = makeInstance({
  id: 'i2',
  name: 'Second run',
  formTypeId: 'tB',
  formType: typeB,
  submittedAt: '2026-01-03T00:00:00Z',
  answers: { a: 1 },
})
const started = makeInstance({
  id: 'i4',
  name: 'Half run',
  formTypeId: 'tA',
  formType: typeA,
  shareToken: 'token-half',
  startedAt: '2026-01-02T12:00:00Z',
})
const scored = makeInstance({
  id: 'i3',
  name: 'Scored run',
  formTypeId: 'tA',
  formType: typeA,
  submittedAt: '2026-01-03T00:00:00Z',
  answers: { mood: 3 },
})

const counts = [
  { formTypeId: 'tA', title: 'Alpha Survey', count: 3 },
  { formTypeId: 'tB', title: 'Beta Survey', count: 1 },
]

async function setup(instances: Form[] = [pending, submitted, scored, started]) {
  const page = await renderPage(FormsListPage, {}, [], true)
  await page.respond('GET', '/forms/counts', counts)
  await page.respond('GET', '/forms', paged(instances))
  return page
}

describe('FormsListPage', () => {
  it('shows a skeleton while loading', async () => {
    const { fixture, http } = await renderPage(FormsListPage, {}, [], true)
    expect((fixture.nativeElement as HTMLElement).querySelector('app-skeleton')).not.toBeNull()
    http.match(() => true)
  })

  it('shows the empty state', async () => {
    const { text } = await setup([])
    expect(text()).toContain('No forms yet.')
  })

  it('lists instances with Pending, In progress and Submitted badges', async () => {
    const { fixture } = await setup()
    const badges = [...(fixture.nativeElement as HTMLElement).querySelectorAll('app-status-badge')]
    expect(badges.map((b) => b.textContent?.trim())).toEqual([
      'Pending',
      'Submitted',
      'Submitted',
      'In progress',
    ])
    expect(badges[3].querySelector('span')!.className).toContain('bg-blue-50')
  })

  it('has the columns that visitors get', async () => {
    const { fixture } = await setup()
    const root = fixture.nativeElement as HTMLElement
    const headers = [...root.querySelectorAll('th')].map((th) => th.textContent!.trim())
    expect(headers).toEqual(['Type', 'Name', 'Status', 'Created', 'Actions'])
  })

  it('opens the respondent link in a new tab until the form is submitted', async () => {
    const { button } = await setup()
    const view = button('View')
    expect(view.map((a) => a.getAttribute('href'))).toEqual([
      `${location.origin}/take/token-abc`,
      '/forms/i2/view',
      '/forms/i3/view',
      `${location.origin}/take/token-half`,
    ])
    expect(view[0].getAttribute('target')).toBe('_blank')
    expect(view[3].getAttribute('target')).toBe('_blank')
    expect(view[1].getAttribute('target')).toBeNull()
  })

  it('shows Results only for submitted instances whose type has calculated values', async () => {
    const { button } = await setup()
    const results = button('Results')
    expect(results).toHaveLength(1)
    expect(results[0].getAttribute('href')).toBe('/forms/i3/results')
  })

  it('filters by type from the sidebar and updates the heading', async () => {
    const { button, text, settle, fixture, respond } = await setup()
    const beta = [...(fixture.nativeElement as HTMLElement).querySelectorAll('aside button')].find(
      (b) => b.textContent?.includes('Beta Survey'),
    ) as HTMLElement
    expect(beta.textContent).toContain('1')
    beta.click()
    await settle()
    await respond('GET', '/forms?formTypeId=tB', paged([submitted]))
    expect(fixture.nativeElement.querySelector('h1').textContent).toBe('Beta Survey')
    expect(text()).toContain('Second run')
    expect(text()).not.toContain('First run')
    button('All types')[0].click()
    await settle()
    await respond('GET', '/forms', paged([pending, submitted]))
    expect(text()).toContain('First run')
  })

  it('says so when the filters match nothing, and clears them', async () => {
    const { button, fixture, respond, settle, text } = await setup()
    const status = fixture.nativeElement.querySelector('select[aria-label=Status]')
    status.value = 'submitted'
    status.dispatchEvent(new Event('change'))
    await settle()
    await respond('GET', '/forms?status=submitted', paged([]))
    expect(text()).toContain('Nothing matches these filters.')
    expect(text()).not.toContain('No forms yet.')
    button('Clear filters')[0].click()
    await settle()
    await respond('GET', '/forms', paged([pending]))
    expect(text()).toContain('First run')
  })

  it('offers a retry after a failure', async () => {
    const { button, respond, settle, text } = await renderPage(FormsListPage, {}, [], true)
    await respond('GET', '/forms/counts', counts)
    await respond('GET', '/forms', 500)
    expect(text()).toContain('Could not load the forms.')
    expect(text()).not.toContain('No forms yet.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', '/forms', paged([pending]))
    expect(text()).toContain('First run')
  })

  it('marks public forms and public responses, and offers the switch only where it applies', async () => {
    const { fixture, button } = await setup([
      makeInstance({ id: 'listed', isPublic: true }),
      makeInstance({ id: 'response', isPublicResponse: true, canBePublic: false }),
      makeInstance({ id: 'private' }),
    ])
    const badges = [
      ...(fixture.nativeElement as HTMLElement).querySelectorAll('[data-testid=public-badge]'),
    ]
    expect(badges.map((b) => b.textContent?.trim())).toEqual(['Public', 'Public response'])
    expect(button('Make private')).toHaveLength(1)
    expect(button('Make public')).toHaveLength(1)
  })

  it('makes a form public after confirmation, and private at once', async () => {
    const { button, respond, settle, text } = await setup([pending])
    button('Make public')[0].click()
    await settle()
    expect(text()).toContain('Make this form public?')
    expect(text()).toContain('Anyone can open and fill in the form')
    button('Make public').at(-1)!.click()
    await settle()
    expect((await respond('PATCH', '/forms/i1', {})).body).toEqual({ isPublic: true })
    await respond('GET', '/forms', paged([{ ...pending, isPublic: true }]))
    expect(text()).not.toContain('Make this form public?')

    button('Make private')[0].click()
    await settle()
    expect((await respond('PATCH', '/forms/i1', {})).body).toEqual({ isPublic: false })
    await respond('GET', '/forms', paged([pending]))
    expect(button('Make public')).toHaveLength(1)
  })

  it('shows why a switch failed', async () => {
    const { button, respond, settle, text } = await setup([{ ...pending, isPublic: true }])
    button('Make private')[0].click()
    await settle()
    await respond('PATCH', '/forms/i1', 500)
    await respond('GET', '/forms', paged([{ ...pending, isPublic: true }]))
    expect(text()).toContain('error')
  })

  it('deletes after confirmation and reloads the list', async () => {
    const { button, respond, settle, text } = await setup()
    button('Delete')[0].click()
    await settle()
    expect(text()).toContain('Delete deployment?')
    button('Delete').at(-1)!.click()
    await settle()
    await respond('DELETE', '/forms/i1')
    await respond('GET', '/forms', paged([submitted, scored]))
    await respond('GET', '/forms/counts', [{ ...counts[0], count: 2 }, counts[1]])
    expect(text()).toContain('2')
    expect(text()).not.toContain('First run')
    expect(text()).not.toContain('Delete deployment?')
  })
})
