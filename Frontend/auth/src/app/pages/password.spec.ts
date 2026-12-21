import { ForgotPasswordPage } from './forgot-password.page'
import { ResetPasswordPage } from './reset-password.page'
import { renderPage } from '../testing'

function helpers(rendered: Awaited<ReturnType<typeof renderPage>>) {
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
  const alert = () => el.querySelector('[role=alert]')?.textContent?.trim()
  return { ...rendered, el, type, submit, alert }
}

describe('ForgotPasswordPage', () => {
  it('sends a code and points to the reset page with the email', async () => {
    const page = helpers(await renderPage(ForgotPasswordPage))
    await page.type('email', ' ada@example.com ')
    await page.submit()
    const req = await page.respond('POST', '/auth/forgotPassword')
    expect(req.body).toEqual({ email: 'ada@example.com' })
    expect(page.el.querySelector('[data-testid=reset-sent]')!.textContent).toContain(
      'ada@example.com',
    )
    const link = page.button('Enter the code')[0] as HTMLAnchorElement
    expect(link.getAttribute('href')).toBe('/reset-password?email=ada@example.com')
  })

  it('checks the email before sending', async () => {
    const page = helpers(await renderPage(ForgotPasswordPage))
    await page.submit()
    expect(page.text()).toContain('Enter your email.')
    page.http.verify()
  })

  it('shows a failure, such as the rate limit', async () => {
    const page = helpers(await renderPage(ForgotPasswordPage))
    await page.type('email', 'ada@example.com')
    await page.submit()
    page.http
      .expectOne('/api/auth/forgotPassword')
      .flush(
        { detail: 'Too many attempts. Try again in a minute.' },
        { status: 429, statusText: 'Too Many' },
      )
    await page.settle()
    expect(page.alert()).toBe('Too many attempts. Try again in a minute.')
  })
  it('keeps the return URL on the reset and sign-in links', async () => {
    const page = helpers(await renderPage(ForgotPasswordPage, { returnUrl: '/activity' }))
    expect(page.button('Back to sign in')[0].getAttribute('href')).toBe(
      '/login?returnUrl=%2Factivity',
    )
    await page.type('email', 'ada@example.com')
    await page.submit()
    await page.respond('POST', '/auth/forgotPassword')
    expect(page.button('Enter the code')[0].getAttribute('href')).toBe(
      '/reset-password?email=ada@example.com&returnUrl=%2Factivity',
    )
  })
})

describe('ResetPasswordPage', () => {
  it('takes the email from the link and changes the password', async () => {
    const page = helpers(await renderPage(ResetPasswordPage, { email: 'ada@example.com' }))
    expect((page.el.querySelector('#email') as HTMLInputElement).value).toBe('ada@example.com')
    await page.type('code', ' C0DE ')
    await page.type('password', 'a brand new passphrase')
    await page.submit()
    const req = await page.respond('POST', '/auth/resetPassword')
    expect(req.body).toEqual({
      email: 'ada@example.com',
      resetCode: 'C0DE',
      newPassword: 'a brand new passphrase',
    })
    expect(page.el.querySelector('[data-testid=reset-done]')).not.toBeNull()
  })

  it('checks every field before sending', async () => {
    const page = helpers(await renderPage(ResetPasswordPage))
    await page.type('password', 'short')
    await page.submit()
    expect(page.text()).toContain('Enter your email.')
    expect(page.text()).toContain('Paste the code from the email.')
    expect(page.text()).toContain('Use at least 12 characters.')
    page.http.verify()
  })

  it('says when the code is wrong', async () => {
    const page = helpers(await renderPage(ResetPasswordPage, { email: 'ada@example.com' }))
    await page.type('code', 'WRONG')
    await page.type('password', 'a brand new passphrase')
    await page.submit()
    page.http
      .expectOne('/api/auth/resetPassword')
      .flush(
        { errors: { invalidToken: ['Invalid token.'] } },
        { status: 400, statusText: 'Bad Request' },
      )
    await page.settle()
    expect(page.alert()).toBe('That code is wrong or has expired.')
  })
  it('links back to sign in with the return URL, before and after the reset', async () => {
    const page = helpers(
      await renderPage(ResetPasswordPage, { email: 'ada@example.com', returnUrl: '/activity' }),
    )
    expect(page.button('Back to sign in')[0].getAttribute('href')).toBe(
      '/login?returnUrl=%2Factivity',
    )
    await page.type('code', 'C0DE')
    await page.type('password', 'a brand new passphrase')
    await page.submit()
    await page.respond('POST', '/auth/resetPassword')
    expect(page.button('Sign in')[0].getAttribute('href')).toBe('/login?returnUrl=%2Factivity')
  })
})
