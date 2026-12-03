import { ResultsPage } from './results.page'
import { makeInstance, makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'
import type { Questionnaire } from '@/types'

const URL = '/questionnaires/q1/'
const scored = {
  pages: [{ name: 'p1', elements: [{ type: 'rating', name: 'mood' }] }],
  calculatedValues: [
    { name: 'mood_score', expression: '{mood} * 2' },
    { name: 'missing', expression: '{nothing}' },
  ],
}

async function setup(q: Questionnaire | number) {
  const page = await renderPage(ResultsPage, { id: 'q1' })
  await page.respond('GET', URL, q)
  const cards = () =>
    [...(page.fixture.nativeElement as HTMLElement).querySelectorAll('.text-3xl')].map((p) =>
      p.textContent?.trim(),
    )
  return { ...page, cards }
}

describe('ResultsPage', () => {
  it('shows a skeleton while loading', async () => {
    const { fixture, http } = await renderPage(ResultsPage, { id: 'q1' })
    expect((fixture.nativeElement as HTMLElement).querySelector('app-skeleton')).not.toBeNull()
    http.match(() => true)
  })

  it('shows not found when the fetch fails', async () => {
    const { text } = await setup(404)
    expect(text()).toContain('Questionnaire not found.')
  })

  it('shows the title, name and Pending without a PDF button', async () => {
    const { text, fixture } = await setup(makeInstance({ name: 'Ada' }))
    expect(fixture.nativeElement.querySelector('h1').textContent.trim()).toBe('Mood Check — Ada')
    expect(text()).toContain('Pending')
    expect(text()).not.toContain('Download PDF')
  })

  it('shows Submitted and opens the PDF from the button', async () => {
    const open = vi.spyOn(window, 'open').mockReturnValue(null)
    const { text, button } = await setup(makeInstance({ submittedAt: '2026-01-03T00:00:00Z' }))
    expect(text()).toContain('Submitted')
    button('Download PDF')[0].click()
    expect(open).toHaveBeenCalledWith('/api/questionnaires/q1/pdf/')
    open.mockRestore()
  })

  it('shows No metrics available without calculated values', async () => {
    const { text } = await setup(
      makeInstance({ questionnaireType: makeType({ questionnaireJson: { pages: [] } }) }),
    )
    expect(text()).toContain('No metrics available.')
  })

  it('evaluates metric cards from the answers, with a dash for missing values', async () => {
    const { cards, text } = await setup(
      makeInstance({
        questionnaireType: makeType({ questionnaireJson: scored }),
        answers: { mood: 4 },
      }),
    )
    expect(text()).toContain('Mood Score')
    expect(cards()).toEqual(['8', '—'])
  })

  it('prefers the snapshot over the live definition', async () => {
    const { cards } = await setup(
      makeInstance({
        questionnaireType: makeType({ questionnaireJson: { pages: [] } }),
        surveyJsonSnapshot: scored,
        answers: { mood: 1 },
      }),
    )
    expect(cards()[0]).toBe('2')
  })

  it('uses stored metrics when present', async () => {
    const { cards } = await setup(
      makeInstance({
        questionnaireType: makeType({ questionnaireJson: scored }),
        answers: { mood: 1 },
        metrics: { mood_score: 99 },
      }),
    )
    expect(cards()[0]).toBe('99')
  })
})
