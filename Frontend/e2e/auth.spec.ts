import { test, expect, type APIRequestContext } from '@playwright/test'
import {
  answerOldLink,
  API,
  Cleanup,
  E2E_OWNER,
  fill,
  OWNER_STATE,
  post,
  shoot,
  trackConsoleErrors,
  uniqueName,
  type Entity,
  publicPage,
} from './helpers'

// Signed-out browser. Seeds go through `owner`, a request context with the e2e owner's session.
test.use({ storageState: { cookies: [], origins: [] } })

// A second account, for wrong passwords and for checking it cannot see the owner's forms.
// Fixed, so runs do not pile up accounts in the dev database.
const OTHER = { email: 'e2e-other@example.com', password: 'e2e other password' }

const surveyJson = {
  pages: [{ name: 'p1', elements: [{ type: 'text', name: 'q1', title: 'Your name' }] }],
}

let owner: APIRequestContext
const cleanup = new Cleanup()

test.beforeAll(async ({ playwright }) => {
  owner = await playwright.request.newContext({ storageState: OWNER_STATE })
  const other = await playwright.request.newContext()
  const res = await other.post(`${API}/auth/register`, { data: OTHER })
  expect([200, 400], await res.text()).toContain(res.status())
  await other.dispose()
})
test.afterEach(async () => cleanup.run(owner))
test.afterAll(async () => owner.dispose())

async function seedForm(): Promise<Entity> {
  const type = await post<Entity>(owner, '/form-types', {
    title: uniqueName('E2E Auth'),
    formJson: surveyJson,
  })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(owner, '/forms', { formTypeId: type.id })
  cleanup.track('/forms', form.id)
  return form
}

test('an owner page sends a signed-out visitor to login, then back', async ({ page }) => {
  const errors = trackConsoleErrors(page)
  await page.goto('/activity')
  await expect(page).toHaveURL(/\/auth\/login\?returnUrl=%2Factivity$/)
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Form Types' })).toHaveCount(0)
  await expect(page.getByRole('navigation', { name: 'Main' })).toHaveCount(0)
  await shoot(page, 'auth-login')

  await fill(page.getByLabel('Email'), E2E_OWNER.email)
  await fill(page.getByLabel('Password'), E2E_OWNER.password)
  await page.getByRole('button', { name: 'Sign in' }).click()

  await expect(page).toHaveURL(/\/activity$/)
  await expect(page.getByTestId('signed-in-email')).toHaveText(E2E_OWNER.email)
  await shoot(page, 'auth-signed-in-header')
  await page.setViewportSize({ width: 390, height: 900 })
  const sidebar = page.getByRole('navigation', { name: 'Main' })
  await expect(sidebar).toHaveCount(0)
  await page.getByRole('button', { name: 'Menu', exact: true }).click()
  await expect(sidebar).toBeVisible()
  await page.screenshot({
    path: 'test-results/screenshots/sidebar-drawer-phone.png',
    animations: 'disabled',
  })
  await sidebar.getByRole('link', { name: 'Forms', exact: true }).click()
  await expect(page).toHaveURL(/\/forms$/)
  await expect(sidebar).toHaveCount(0)
  // The 401 from /auth/token at startup is the expected signed-out answer.
  expect(errors.filter((e) => !e.includes('401'))).toEqual([])
})

test('an old sign-in link opens the auth app with the same query', async ({ page }) => {
  const errors = trackConsoleErrors(page)
  for (const path of ['/login', '/register', '/forgot-password', '/reset-password']) {
    await page.goto(`${path}?returnUrl=%2Fbatteries`)
    await expect(page).toHaveURL(new RegExp(`/auth${path}\\?returnUrl=%2Fbatteries$`))
    await expect(page.getByRole('navigation', { name: 'Main' })).toHaveCount(0)
  }
  await page.getByRole('link', { name: 'Browse public forms' }).click()
  await expect(page).toHaveURL(/\/forms$/)
  await expect(page.getByRole('navigation', { name: 'Main' })).toBeVisible()
  expect(errors.filter((e) => !e.includes('401'))).toEqual([])
})

test('a wrong password shows a message and keeps the visitor on login', async ({ page }) => {
  await page.goto('/auth/login')
  await fill(page.getByLabel('Email'), OTHER.email)
  await fill(page.getByLabel('Password'), 'not the right password')
  await page.getByRole('button', { name: 'Sign in' }).click()

  await expect(page.getByRole('alert')).toHaveText('Wrong email or password.')
  await expect(page).toHaveURL(/\/auth\/login$/)
  await shoot(page, 'auth-login-error')

  // A correct login resets the failed count, so reruns never lock the account.
  await fill(page.getByLabel('Password'), OTHER.password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/form-types$/)
})

test('register checks the password length and reports a taken email', async ({ page }) => {
  await page.goto('/auth/login')
  await page.getByRole('link', { name: 'Create one' }).click()
  await expect(page.getByRole('heading', { name: 'Create an account' })).toBeVisible()

  await fill(page.getByLabel('Email'), OTHER.email)
  await fill(page.getByLabel('Password'), 'short')
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByText('Use at least 12 characters.')).toBeVisible()
  await shoot(page, 'auth-register-validation')

  await fill(page.getByLabel('Password'), OTHER.password)
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByRole('alert')).toContainText('is already taken.')
})

test('sign out ends the session', async ({ page }) => {
  await page.goto('/auth/login')
  await fill(page.getByLabel('Email'), OTHER.email)
  await fill(page.getByLabel('Password'), OTHER.password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByTestId('signed-in-email')).toHaveText(OTHER.email)

  await page.goto('/forms')
  await expect(page.getByRole('link', { name: 'Form Types' })).toBeVisible()
  await page.getByRole('button', { name: 'Sign out' }).click()

  await expect(page).toHaveURL(/\/auth\/login$/)
  await expect(page.getByRole('link', { name: 'Form Types' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /copy link|delete/i })).toHaveCount(0)
  for (const path of ['form-types', 'battery-types', 'activity']) {
    await page.goto(`/${path}`)
    await expect(page).toHaveURL(new RegExp(`/auth/login\\?returnUrl=%2F${path}$`))
  }
  await page.goto('/')
  await expect(page).toHaveURL(/\/forms$/)
})

test('a respondent opens a take link without an account', async ({ page }) => {
  const errors = trackConsoleErrors(page)
  const form = await seedForm()

  await page.goto(publicPage(`/take/${form.shareToken}`))

  await expect(page.getByText('Your name')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Sign out' })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Forms', exact: true })).toHaveCount(0)
  // Only the logo: a respondent came for one form.
  await expect(page.getByRole('link', { name: 'Sign in' })).toHaveCount(0)
  await shoot(page, 'auth-take-signed-out')

  // A link from before it named the organisation opens the same form.
  await answerOldLink(page, form.shareToken)
  await page.goto(`/take/${form.shareToken}`)
  await expect(page).toHaveURL(new RegExp(`${publicPage(`/take/${form.shareToken}`)}$`))
  await expect(page.getByText('Your name')).toBeVisible()
  expect(errors.filter((e) => !e.includes('401'))).toEqual([])
})

test("another user cannot open the owner's results", async ({ page }) => {
  const form = await seedForm()
  await page.goto('/auth/login')
  await fill(page.getByLabel('Email'), OTHER.email)
  await fill(page.getByLabel('Password'), OTHER.password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/form-types$/)

  await page.goto(`/forms/${form.id}/results`)

  await expect(page.getByText('Form not found.')).toBeVisible()
  await page.goto('/forms')
  await expect(page.getByText(form.id)).toHaveCount(0)
})

// A third account that only this test uses. The flow starts with a reset, so it never
// needs the password an earlier run left behind.
const RESET = { email: 'e2e-reset@example.com', password: 'e2e reset password zero' }

async function mailbox(request: APIRequestContext, email: string) {
  const res = await request.get(`${API}/auth/dev/mailbox/${email}`)
  expect(res.status(), 'the API needs Auth:DevMailbox (on in Development)').toBe(200)
  return (await res.json()) as { kind: string; secret: string }
}

test('forgot password, reset with the emailed code, then change it on the account page', async ({
  page,
  playwright,
}) => {
  const errors = trackConsoleErrors(page)
  const anon = await playwright.request.newContext()
  const register = await anon.post(`${API}/auth/register`, { data: RESET })
  expect([200, 400]).toContain(register.status())
  // Reset codes go only to confirmed addresses.
  await anon.post(`${API}/auth/resendConfirmationEmail`, { data: { email: RESET.email } })
  const confirm = await mailbox(anon, RESET.email)
  expect(confirm.kind).toBe('Confirmation link')
  const link = new URL(confirm.secret)
  expect((await anon.get(`${API.replace(/\/api$/, '')}${link.pathname}${link.search}`)).ok()).toBe(
    true,
  )

  // The whole flow stays in the auth layout and keeps the guard's return URL.
  const sidebar = page.getByRole('navigation', { name: 'Main' })
  await page.goto('/activity')
  await expect(page).toHaveURL(/\/auth\/login\?returnUrl=%2Factivity$/)
  await page.getByRole('link', { name: 'Forgot password?' }).click()
  await expect(page.getByRole('heading', { name: 'Reset your password' })).toBeVisible()
  await expect(page).toHaveURL(/\/auth\/forgot-password\?returnUrl=%2Factivity$/)
  await expect(sidebar).toHaveCount(0)
  await fill(page.getByLabel('Email'), RESET.email)
  await page.getByRole('button', { name: 'Send code' }).click()
  await expect(page.getByTestId('reset-sent')).toContainText(RESET.email)
  await shoot(page, 'auth-forgot-sent')
  await page.getByRole('link', { name: 'Enter the code' }).click()
  await expect(page.getByRole('heading', { name: 'Choose a new password' })).toBeVisible()
  await expect(page).toHaveURL(/returnUrl=%2Factivity$/)
  await expect(sidebar).toHaveCount(0)

  await expect(page.getByLabel('Email')).toHaveValue(RESET.email)
  const code = await mailbox(anon, RESET.email)
  expect(code.kind).toBe('Password reset code')
  await fill(page.getByLabel('Reset code'), code.secret)
  const first = 'e2e reset password one'
  await fill(page.getByLabel('New password'), first)
  await shoot(page, 'auth-reset')
  await page.getByRole('button', { name: 'Change password' }).click()
  await expect(page.getByTestId('reset-done')).toBeVisible()

  await page.getByTestId('reset-done').getByRole('link', { name: 'Sign in' }).click()
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
  await expect(sidebar).toHaveCount(0)
  await fill(page.getByLabel('Email'), RESET.email)
  await fill(page.getByLabel('Password'), first)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/activity$/)
  await expect(page.getByTestId('signed-in-email')).toHaveText(RESET.email)

  await page.getByTestId('signed-in-email').click()
  await expect(page).toHaveURL(/\/account$/)
  await expect(page.getByTestId('email-confirmed')).toBeVisible()
  await fill(page.getByLabel('Current password'), first)
  await fill(page.getByLabel('New password'), RESET.password)
  await page.getByRole('button', { name: 'Change password' }).click()
  await expect(page.getByRole('status')).toHaveText('Password changed.')
  await shoot(page, 'auth-account')

  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page).toHaveURL(/\/auth\/login$/)
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
  await fill(page.getByLabel('Email'), RESET.email)
  await fill(page.getByLabel('Password'), RESET.password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/form-types$/)
  await anon.dispose()
  expect(errors.filter((e) => !e.includes('401'))).toEqual([])
})
