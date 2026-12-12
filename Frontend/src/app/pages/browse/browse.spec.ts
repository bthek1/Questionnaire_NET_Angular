import { TestBed } from '@angular/core/testing'
import { CreatedInstances } from '@/lib/created-instances'
import { BrowsePreviewPage } from './preview.page'
import { makeInstance } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

describe('BrowsePreviewPage', () => {
  beforeEach(() => localStorage.removeItem('createdInstances'))
  const formJson = { title: 'Feedback survey', pages: [{ name: 'p1' }, { name: 'p2' }] }
  const spring = makeInstance({
    id: 'q1',
    name: 'Spring',
    formType: { ...makeInstance().formType, title: 'Visitor Feedback', formJson },
  })

  it('shows the whole form read-only', async () => {
    const { respond, text, survey } = await renderPage(BrowsePreviewPage, { id: 'q1' })
    await respond('GET', '/forms/q1', spring)
    expect(text()).toContain('Visitor Feedback')
    expect(text()).toContain('Spring')
    expect(text()).toContain('Each change you make in a form is recorded')
    expect(survey()!.readOnly()).toBe(true)
    expect(survey()!.surveyJson()).toEqual({ ...formJson, questionsOnPageMode: 'singlePage' })
  })

  it('starts a copy for this visitor and opens its take page', async () => {
    const { respond, button, settle, text, navigate } = await renderPage(BrowsePreviewPage, {
      id: 'q1',
    })
    await respond('GET', '/forms/q1', spring)
    button('Start')[0].click()
    await settle()
    expect(text()).toContain('Starting…')
    await respond('POST', '/forms/q1/responses', { id: 'copy', shareToken: 'mine' })
    expect(navigate).toHaveBeenCalledWith(['/take', 'mine'])
    expect(TestBed.inject(CreatedInstances).token('copy')).toBe('mine')
  })

  it('sends one request for a double click, because each start stores a form', async () => {
    const { respond, button, settle, http } = await renderPage(BrowsePreviewPage, { id: 'q1' })
    await respond('GET', '/forms/q1', spring)
    const start = button('Start')[0]
    start.click()
    await settle()
    start.click()
    expect(http.match({ method: 'POST', url: '/api/forms/q1/responses' })).toHaveLength(1)
  })

  it('shows the reason when a start is refused, and allows another try', async () => {
    const { respond, button, settle, fixture, navigate } = await renderPage(BrowsePreviewPage, {
      id: 'q1',
    })
    await respond('GET', '/forms/q1', spring)
    button('Start')[0].click()
    await settle()
    await respond('POST', '/forms/q1/responses', 429)
    expect(fixture.nativeElement.querySelector('[role=alert]').textContent).toBe('error')
    expect((button('Start')[0] as HTMLButtonElement).disabled).toBe(false)
    expect(navigate).not.toHaveBeenCalled()
  })

  it('explains a missing or private form and links back', async () => {
    const { respond, text, button } = await renderPage(BrowsePreviewPage, { id: 'nope' })
    await respond('GET', '/forms/nope', 404)
    expect(text()).toContain('It may have been removed or made private.')
    expect(button('See all forms')[0].getAttribute('href')).toBe('/forms')
  })
})
