import { AccountPage } from './account.page'
import { renderPage } from '@/testing/page'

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

describe('AccountPage', () => {
  async function setup(isEmailConfirmed: boolean) {
    const page = helpers(await renderPage(AccountPage))
    await page.respond('GET', '/auth/manage/info', { email: 'ada@example.com', isEmailConfirmed })
    return page
  }

  it('shows a confirmed email', async () => {
    const page = await setup(true)
    expect(page.text()).toContain('ada@example.com')
    expect(page.el.querySelector('[data-testid=email-confirmed]')).not.toBeNull()
  })

  it('offers to resend the confirmation for an unconfirmed email', async () => {
    const page = await setup(false)
    expect(page.el.querySelector('[data-testid=email-unconfirmed]')).not.toBeNull()
    page.button('Send confirmation email')[0].click()
    const req = await page.respond('POST', '/auth/resendConfirmationEmail')
    expect(req.body).toEqual({ email: 'ada@example.com' })
    expect(page.text()).toContain('Confirmation email sent.')
  })

  it('stays usable when the confirmation email cannot be sent', async () => {
    const page = await setup(false)
    page.button('Send confirmation email')[0].click()
    await page.respond('POST', '/auth/resendConfirmationEmail', 500)
    expect(page.text()).not.toContain('Confirmation email sent.')
    expect((page.button('Send confirmation email')[0] as HTMLButtonElement).disabled).toBe(false)
  })

  it('changes the password and clears the fields', async () => {
    const page = await setup(true)
    await page.type('current', 'correct horse battery')
    await page.type('new', 'a brand new passphrase')
    await page.submit()
    const req = await page.respond('POST', '/auth/manage/info', {
      email: 'ada@example.com',
      isEmailConfirmed: true,
    })
    expect(req.body).toEqual({
      oldPassword: 'correct horse battery',
      newPassword: 'a brand new passphrase',
    })
    expect(page.el.querySelector('[role=status]')!.textContent).toContain('Password changed.')
    expect((page.el.querySelector('#current') as HTMLInputElement).value).toBe('')
    expect(page.text()).not.toContain('Enter your current password.')
    expect(page.text()).not.toContain('Choose a new password.')
  })

  it('checks the fields and reports a wrong current password', async () => {
    const page = await setup(true)
    await page.submit()
    expect(page.text()).toContain('Enter your current password.')
    expect(page.text()).toContain('Choose a new password.')
    await page.type('current', 'wrong')
    await page.type('new', 'a brand new passphrase')
    await page.submit()
    page.http
      .expectOne('/api/auth/manage/info')
      .flush(
        { errors: { passwordMismatch: ['Incorrect password.'] } },
        { status: 400, statusText: 'Bad Request' },
      )
    await page.settle()
    expect(page.alert()).toBe('Your current password is wrong.')
  })

  it('says when the account cannot be loaded', async () => {
    const page = helpers(await renderPage(AccountPage))
    await page.respond('GET', '/auth/manage/info', 500)
    expect(page.text()).toContain('Could not load your account.')
  })
})
