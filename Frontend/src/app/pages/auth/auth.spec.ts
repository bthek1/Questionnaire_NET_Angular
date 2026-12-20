import type { Type } from '@angular/core'
import { LoginPage } from './login.page'
import { RegisterPage } from './register.page'
import { renderPage } from '@/testing/page'

const user = { id: 'u1', email: 'ada@example.com' }

async function setup(
  page: Type<LoginPage | RegisterPage>,
  allowRegistration = true,
  returnUrl?: string,
) {
  const rendered = await renderPage(page, returnUrl ? { returnUrl } : {})
  await rendered.respond('GET', '/auth/config', { allowRegistration })
  const el = rendered.fixture.nativeElement as HTMLElement
  const type = async (id: string, value: string) => {
    const input = el.querySelector(`#${id}`) as HTMLInputElement
    input.value = value
    input.dispatchEvent(new Event('input'))
    await rendered.settle()
  }
  const submit = () => {
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
    return rendered.settle()
  }
  return { ...rendered, el, type, submit }
}

describe('LoginPage', () => {
  it('signs in and returns to the page the guard came from', async () => {
    const { type, submit, respond, navigateByUrl } = await setup(
      LoginPage,
      true,
      '/forms/f1/results',
    )
    await type('email', '  ada@example.com ')
    await type('password', 'correct horse battery')
    await submit()
    const login = await respond('POST', '/auth/login?useCookies=true')
    expect(login.body).toEqual({ email: 'ada@example.com', password: 'correct horse battery' })
    await respond('POST', '/auth/token', { user })
    expect(navigateByUrl).toHaveBeenCalledWith('/forms/f1/results')
  })

  it('goes to the form types without a safe return URL', async () => {
    const { type, submit, respond, navigateByUrl } = await setup(
      LoginPage,
      true,
      'https://evil.example',
    )
    await type('email', 'ada@example.com')
    await type('password', 'x')
    await submit()
    await respond('POST', '/auth/login?useCookies=true')
    await respond('POST', '/auth/token', { user })
    expect(navigateByUrl).toHaveBeenCalledWith('/form-types')
  })

  it('checks the fields before sending anything', async () => {
    const { type, submit, text, http } = await setup(LoginPage)
    await submit()
    expect(text()).toContain('Enter your email.')
    expect(text()).toContain('Enter your password.')
    await type('email', 'not an email')
    expect(text()).toContain('Enter a valid email address.')
    http.verify()
  })

  it('shows why the login failed and stays on the page', async () => {
    const { type, submit, http, settle, el, navigateByUrl } = await setup(LoginPage)
    await type('email', 'ada@example.com')
    await type('password', 'wrong password')
    await submit()
    expect(el.querySelector('button[type=submit]')!.textContent).toContain('Signing in…')
    http
      .expectOne('/api/auth/login?useCookies=true')
      .flush({ detail: 'Failed' }, { status: 401, statusText: 'Unauthorized' })
    await settle()
    expect(el.querySelector('[role=alert]')!.textContent).toContain('Wrong email or password.')
    expect(navigateByUrl).not.toHaveBeenCalled()
  })

  it.each([
    [true, true],
    [false, false],
  ])('offers registration when it is on (%s)', async (allowRegistration, shown) => {
    expect((await setup(LoginPage, allowRegistration)).text().includes('Create one')).toBe(shown)
  })
})

describe('RegisterPage', () => {
  it('creates the account, signs in and returns', async () => {
    const { type, submit, respond, navigateByUrl } = await setup(RegisterPage, true, '/batteries')
    await type('email', 'ada@example.com')
    await type('password', 'only lower case words')
    await submit()
    const register = await respond('POST', '/auth/register')
    expect(register.body).toEqual({ email: 'ada@example.com', password: 'only lower case words' })
    await respond('POST', '/auth/login?useCookies=true')
    await respond('POST', '/auth/token', { user })
    expect(navigateByUrl).toHaveBeenCalledWith('/batteries')
  })

  it('asks for 12 characters before sending anything', async () => {
    const { type, submit, text, http } = await setup(RegisterPage)
    expect(text()).toContain('At least 12 characters.')
    await type('email', 'ada@example.com')
    await type('password', 'short')
    await submit()
    expect(text()).toContain('Use at least 12 characters.')
    http.verify()
  })

  it('shows the server message, such as a taken email', async () => {
    const { type, submit, http, settle, el, navigateByUrl } = await setup(RegisterPage)
    await type('email', 'ada@example.com')
    await type('password', 'only lower case words')
    await submit()
    http
      .expectOne('/api/auth/register')
      .flush(
        { errors: { duplicateUserName: ["Username 'ada@example.com' is already taken."] } },
        { status: 400, statusText: 'Bad Request' },
      )
    await settle()
    expect(el.querySelector('[role=alert]')!.textContent).toContain('is already taken.')
    expect(navigateByUrl).not.toHaveBeenCalled()
  })

  it('says registration is off instead of showing the form', async () => {
    const { el } = await setup(RegisterPage, false)
    expect(el.querySelector('[data-testid=registration-off]')).not.toBeNull()
    expect(el.querySelector('form')).toBeNull()
  })
})

// The guard's return URL must survive every step of the sign-in flow.
describe('sign-in flow links', () => {
  const hrefs = (el: HTMLElement) =>
    [...el.querySelectorAll('a')].map((a) => a.getAttribute('href'))

  it('keeps the return URL from login to register and to forgot password', async () => {
    const { el } = await setup(LoginPage, true, '/activity')
    expect(hrefs(el)).toContain('/register?returnUrl=%2Factivity')
    expect(hrefs(el)).toContain('/forgot-password?returnUrl=%2Factivity')
  })

  it('keeps the return URL from register to login', async () => {
    const { el } = await setup(RegisterPage, true, '/activity')
    expect(hrefs(el)).toContain('/login?returnUrl=%2Factivity')
  })

  it('links without a return URL when there is none', async () => {
    const { el } = await setup(LoginPage)
    expect(hrefs(el)).toContain('/register')
    expect(hrefs(el)).toContain('/forgot-password')
  })
})
