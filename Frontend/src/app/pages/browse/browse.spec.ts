import { BrowsePreviewPage } from './preview.page'
import { renderPage } from '@/testing/page'

const spring = {
  id: 'q1',
  title: 'Visitor Feedback',
  name: 'Spring',
  createdAt: '2026-01-02T00:00:00Z',
}

describe('BrowsePreviewPage', () => {
  const formJson = { title: 'Feedback survey', pages: [{ name: 'p1' }, { name: 'p2' }] }

  it('shows the whole form read-only', async () => {
    const { respond, text, survey } = await renderPage(BrowsePreviewPage, { id: 'q1' })
    await respond('GET', '/public/forms/q1', { ...spring, formJson })
    expect(text()).toContain('Visitor Feedback')
    expect(text()).toContain('Spring')
    expect(survey()!.readOnly()).toBe(true)
    expect(survey()!.surveyJson()).toEqual({ ...formJson, questionsOnPageMode: 'singlePage' })
  })

  it('starts a copy for this visitor and opens its take page', async () => {
    const { respond, button, settle, text, navigate } = await renderPage(BrowsePreviewPage, {
      id: 'q1',
    })
    await respond('GET', '/public/forms/q1', { ...spring, formJson })
    button('Start')[0].click()
    await settle()
    expect(text()).toContain('Starting…')
    await respond('POST', '/public/forms/q1/responses', { shareToken: 'mine' })
    expect(navigate).toHaveBeenCalledWith(['/take', 'mine'])
  })

  it('sends one request for a double click, because each start stores a form', async () => {
    const { respond, button, settle, http } = await renderPage(BrowsePreviewPage, { id: 'q1' })
    await respond('GET', '/public/forms/q1', { ...spring, formJson })
    const start = button('Start')[0]
    start.click()
    await settle()
    start.click()
    expect(http.match({ method: 'POST', url: '/api/public/forms/q1/responses' })).toHaveLength(1)
  })

  it('shows the reason when a start is refused, and allows another try', async () => {
    const { respond, button, settle, fixture, navigate } = await renderPage(BrowsePreviewPage, {
      id: 'q1',
    })
    await respond('GET', '/public/forms/q1', { ...spring, formJson })
    button('Start')[0].click()
    await settle()
    await respond('POST', '/public/forms/q1/responses', 429)
    expect(fixture.nativeElement.querySelector('[role=alert]').textContent).toBe('error')
    expect((button('Start')[0] as HTMLButtonElement).disabled).toBe(false)
    expect(navigate).not.toHaveBeenCalled()
  })

  it('explains a missing or private form and links back', async () => {
    const { respond, text, button } = await renderPage(BrowsePreviewPage, { id: 'nope' })
    await respond('GET', '/public/forms/nope', 404)
    expect(text()).toContain('It may have been removed or made private.')
    expect(button('See all forms')[0].getAttribute('href')).toBe('/instances/forms')
  })
})
