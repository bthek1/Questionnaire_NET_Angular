import { NewFormTypePage } from './new.page'
import { TEMPLATES } from './templates'
import { renderPage } from '@/testing/page'

async function setup() {
  const page = await renderPage(NewFormTypePage)
  const el = page.fixture.nativeElement as HTMLElement
  const title = el.querySelector('#title') as HTMLInputElement
  const type = async (value: string) => {
    title.value = value
    title.dispatchEvent(new Event('input'))
    await page.settle()
  }
  const submit = () => {
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
    return page.settle()
  }
  return { ...page, el, title, type, submit }
}

describe('NewFormTypePage', () => {
  it('renders the heading and every template', async () => {
    const { text } = await setup()
    expect(text()).toContain('New Form')
    for (const t of TEMPLATES) expect(text()).toContain(t.label)
  })

  it('requires a title and sends no request without one', async () => {
    const { submit, text, http } = await setup()
    await submit()
    expect(text()).toContain('Title is required')
    http.verify()
  })

  it('rejects a title over 120 characters', async () => {
    const { type, submit, text, http } = await setup()
    await type('x'.repeat(121))
    expect(text()).toContain('Title must be 120 characters or fewer')
    expect(text()).toContain('121/120')
    await submit()
    http.verify()
  })

  it('creates from the chosen template and opens the editor', async () => {
    const { type, submit, respond, navigate, settle, el } = await setup()
    const quiz = TEMPLATES.find((t) => t.id === 'quiz')!
    await type('  Team Quiz  ')
    const quizButton = [...el.querySelectorAll('button')].find((b) =>
      b.textContent?.includes(quiz.label),
    )!
    quizButton.click()
    await settle()
    await submit()
    const req = await respond('POST', '/form-types', { id: 'new-id' })
    expect(req.body).toEqual({ title: 'Team Quiz', formJson: quiz.formJson, isPublic: true })
    expect(navigate).toHaveBeenCalledWith(['/form-types', 'new-id', 'json'])
  })

  it('creates a private type', async () => {
    const { type, submit, respond, settle, el } = await setup()
    await type('Secret')
    const radios = [...el.querySelectorAll<HTMLInputElement>('input[name=access]')]
    expect(radios.map((r) => r.checked)).toEqual([true, false])
    radios[1].click()
    await settle()
    await submit()
    const req = await respond('POST', '/form-types', { id: 'new-id' })
    expect(req.body).toMatchObject({ title: 'Secret', isPublic: false })
  })

  it('shows an error when creation fails', async () => {
    const { type, submit, respond, text, navigate } = await setup()
    await type('Survey')
    await submit()
    expect(text()).toContain('Creating…')
    await respond('POST', '/form-types', 500)
    expect(text()).toContain('Failed to create form. Please try again.')
    expect(navigate).not.toHaveBeenCalled()
  })
})
