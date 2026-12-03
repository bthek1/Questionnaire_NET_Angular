import { QuestionnairesListPage } from './list.page'
import { makeInstance, makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const typeA = makeType({ id: 'tA', title: 'Alpha Survey' })
const typeB = makeType({ id: 'tB', title: 'Beta Survey', questionnaireJson: { pages: [] } })
const pending = makeInstance({ id: 'i1', name: 'First run', questionnaireTypeId: 'tA', questionnaireType: typeA })
const submitted = makeInstance({
  id: 'i2',
  name: 'Second run',
  questionnaireTypeId: 'tB',
  questionnaireType: typeB,
  submittedAt: '2026-01-03T00:00:00Z',
  answers: { a: 1 },
})
const scored = makeInstance({
  id: 'i3',
  name: 'Scored run',
  questionnaireTypeId: 'tA',
  questionnaireType: typeA,
  submittedAt: '2026-01-03T00:00:00Z',
  answers: { mood: 3 },
})

async function setup(instances: unknown = [pending, submitted, scored]) {
  const page = await renderPage(QuestionnairesListPage)
  await page.respond('GET', '/questionnaire-types/', [typeA, typeB])
  await page.respond('GET', '/questionnaires/', instances)
  return page
}

describe('QuestionnairesListPage', () => {
  it('shows a skeleton while loading', async () => {
    const { fixture, http } = await renderPage(QuestionnairesListPage)
    expect((fixture.nativeElement as HTMLElement).querySelector('app-skeleton')).not.toBeNull()
    http.match(() => true)
  })

  it('shows the empty state', async () => {
    const { text } = await setup([])
    expect(text()).toContain('No questionnaires deployed yet.')
  })

  it('accepts a paginated response', async () => {
    const { text } = await setup({ results: [pending] })
    expect(text()).toContain('First run')
  })

  it('lists instances with Submitted and Pending badges', async () => {
    const { text } = await setup()
    expect(text()).toContain('First run')
    expect(text()).toContain('Second run')
    expect(text()).toContain('Pending')
    expect(text()).toContain('Submitted')
  })

  it('shows Results only for submitted instances whose type has calculated values', async () => {
    const { button } = await setup()
    const results = button('Results')
    expect(results).toHaveLength(1)
    expect(results[0].getAttribute('href')).toBe('/questionnaires/i3/results')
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

  it('deletes after confirmation and reloads the list', async () => {
    const { button, respond, settle, text } = await setup()
    button('Delete')[0].click()
    await settle()
    expect(text()).toContain('Delete deployment?')
    button('Delete').at(-1)!.click()
    await settle()
    await respond('DELETE', '/questionnaires/i1/')
    await respond('GET', '/questionnaires/', [submitted, scored])
    expect(text()).not.toContain('First run')
    expect(text()).not.toContain('Delete deployment?')
  })
})
