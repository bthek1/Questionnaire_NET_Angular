import { FormViewPage } from './view.page'
import { makeInstance, makeType } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'
import type { Form } from '@/types'

const liveJson = makeType().formJson
const snapshot = { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'old' }] }] }

async function setup(q: Form | number = makeInstance()) {
  const page = await renderPage(FormViewPage, { id: 'q1' })
  await page.respond('GET', '/forms/q1', q)
  const el = page.fixture.nativeElement as HTMLElement
  const restored = () => page.survey()!.restore.mock.calls.at(-1)?.[0]
  return { ...page, el, restored }
}

describe('FormViewPage', () => {
  it('shows not found when the form fetch fails', async () => {
    const { text, survey } = await setup(404)
    expect(text()).toContain('Form not found.')
    expect(survey()).toBeUndefined()
  })

  it('renders the live form read-only on one page before submit', async () => {
    const { survey, text, el, restored } = await setup()
    expect(text()).toContain('Mood Check - Run')
    expect(text()).toContain('Pending')
    expect(survey()!.surveyJson()).toEqual({ ...liveJson, questionsOnPageMode: 'singlePage' })
    expect(survey()!.readOnly()).toBe(true)
    expect(el.querySelector('[data-testid="view-no-answers"]')).not.toBeNull()
    expect(restored()).toEqual({ data: {}, pageNo: 0 })
  })

  it('renders the submitted snapshot with the stored answers', async () => {
    const { survey, text, el, restored } = await setup(
      makeInstance({
        submittedAt: '2026-01-03T00:00:00Z',
        surveyJsonSnapshot: snapshot,
        answers: { old: 'kept' },
      }),
    )
    expect(text()).toContain('Submitted')
    expect(survey()!.surveyJson()).toEqual({ ...snapshot, questionsOnPageMode: 'singlePage' })
    expect(el.querySelector('[data-testid="view-no-answers"]')).toBeNull()
    expect(restored()).toEqual({ data: { old: 'kept' }, pageNo: 0 })
  })

  it('links back to the list and to the results', async () => {
    const { button } = await setup()
    expect(button('← Back')[0].getAttribute('href')).toBe('/forms')
    expect(button('Results')[0].getAttribute('href')).toBe('/forms/q1/results')
  })
})
