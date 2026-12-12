import { BrowseListPage } from './list.page'
import { BrowsePreviewPage } from './preview.page'
import { renderPage } from '@/testing/page'

const spring = {
  id: 'q1',
  title: 'Visitor Feedback',
  name: 'Spring',
  createdAt: '2026-01-02T00:00:00Z',
}
const unnamed = { ...spring, id: 'q2', title: 'Mood Check', name: '' }

describe('BrowseListPage', () => {
  it('shows a skeleton while loading', async () => {
    const { fixture, http } = await renderPage(BrowseListPage)
    expect(fixture.nativeElement.querySelector('app-skeleton')).not.toBeNull()
    http.match(() => true)
  })

  it('links every open form to its preview', async () => {
    const { fixture, respond, text } = await renderPage(BrowseListPage)
    await respond('GET', '/public/forms', [spring, unnamed])
    const cards = [
      ...(fixture.nativeElement as HTMLElement).querySelectorAll('[data-testid=open-form]'),
    ]
    expect(cards.map((c) => c.getAttribute('href'))).toEqual(['/browse/q1', '/browse/q2'])
    expect(cards[0].textContent).toContain('Spring')
    expect(text()).toContain('You do not need an account.')
  })

  it('says when there are none', async () => {
    const { respond, text } = await renderPage(BrowseListPage)
    await respond('GET', '/public/forms', [])
    expect(text()).toContain('There are no open forms right now.')
  })

  it('offers a retry after a failure', async () => {
    const { respond, text, button, settle } = await renderPage(BrowseListPage)
    await respond('GET', '/public/forms', 500)
    expect(text()).toContain('Could not load the forms.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', '/public/forms', [spring])
    expect(text()).toContain('Visitor Feedback')
  })
})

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
    expect(button('See the open forms')[0].getAttribute('href')).toBe('/browse')
  })
})
