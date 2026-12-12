import { FormsListPage } from './list.page'
import { makeInstance, makeType } from '@/testing/fixtures'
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

async function setup(instances: unknown = [pending, submitted, scored, started]) {
  const page = await renderPage(FormsListPage)
  await page.respond('GET', '/form-types', [typeA, typeB])
  await page.respond('GET', '/forms', instances)
  return page
}

describe('FormsListPage', () => {
  it('shows a skeleton while loading', async () => {
    const { fixture, http } = await renderPage(FormsListPage)
    expect((fixture.nativeElement as HTMLElement).querySelector('app-skeleton')).not.toBeNull()
    http.match(() => true)
  })

  it('shows the empty state', async () => {
    const { text } = await setup([])
    expect(text()).toContain('No forms deployed yet.')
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
    const { button, text, settle, fixture } = await setup()
    const beta = [...(fixture.nativeElement as HTMLElement).querySelectorAll('aside button')].find(
      (b) => b.textContent?.includes('Beta Survey'),
    ) as HTMLElement
    expect(beta.textContent).toContain('1')
    beta.click()
    await settle()
    expect(fixture.nativeElement.querySelector('h1').textContent).toBe('Beta Survey')
    expect(text()).toContain('Second run')
    expect(text()).not.toContain('First run')
    button('All types')[0].click()
    await settle()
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
    expect(text()).toContain('Anyone can see the form and its name')
    button('Make public').at(-1)!.click()
    await settle()
    expect((await respond('PATCH', '/forms/i1', {})).body).toEqual({ isPublic: true })
    await respond('GET', '/forms', [{ ...pending, isPublic: true }])
    expect(text()).not.toContain('Make this form public?')

    button('Make private')[0].click()
    await settle()
    expect((await respond('PATCH', '/forms/i1', {})).body).toEqual({ isPublic: false })
    await respond('GET', '/forms', [pending])
    expect(button('Make public')).toHaveLength(1)
  })

  it('shows why a switch failed', async () => {
    const { button, respond, settle, text } = await setup([{ ...pending, isPublic: true }])
    button('Make private')[0].click()
    await settle()
    await respond('PATCH', '/forms/i1', 500)
    await respond('GET', '/forms', [{ ...pending, isPublic: true }])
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
    await respond('GET', '/forms', [submitted, scored])
    expect(text()).not.toContain('First run')
    expect(text()).not.toContain('Delete deployment?')
  })
})
