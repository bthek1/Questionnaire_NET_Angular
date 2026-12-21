import { test, expect, type BrowserContext } from '@playwright/test'
import { API, BASE_URL, E2E_OWNER, publicPage, trackConsoleErrors } from './helpers'

// The session cookie reaches only /api/auth; the rest of the API reads a 5-minute access token,
// which the app renews. A test cannot wait 5 minutes, so it puts a refused token in the cookie.

const refusedToken = (context: BrowserContext) =>
  context.addCookies([
    {
      name: 'access',
      value: 'refused',
      domain: 'localhost',
      path: '/api',
      httpOnly: true,
      sameSite: 'Strict',
    },
  ])

const accessCookie = async (context: BrowserContext) =>
  (await context.cookies(`${BASE_URL}/api`)).find((c) => c.name === 'access')?.value

test('an owner whose access token expired keeps working', async ({ page, context }) => {
  const errors = trackConsoleErrors(page)
  await page.goto('/form-types')
  await expect(page.getByRole('heading', { name: 'Form Types', level: 1 })).toBeVisible()

  await refusedToken(context)
  const renewed = page.waitForResponse(
    (r) => r.url().endsWith('/api/auth/token') && r.status() === 200,
  )
  await page.getByRole('link', { name: 'Battery Types' }).first().click()

  await renewed
  await expect(page.getByRole('heading', { name: 'Battery Types', level: 1 })).toBeVisible()
  await expect(page).toHaveURL(/\/battery-types$/)
  expect(await accessCookie(context)).not.toBe('refused')
  // The browser logs the refused request before the app sends it again.
  expect(errors.filter((e) => !e.includes('401'))).toEqual([])
})

test('when the session has ended, an owner page goes to login and a public page stays', async ({
  browser,
}) => {
  const context = await browser.newContext({
    baseURL: BASE_URL,
    storageState: { cookies: [], origins: [] },
  })
  const login = await context.request.post(`${API}/auth/login?useCookies=true`, { data: E2E_OWNER })
  expect(login.status()).toBe(200)
  const page = await context.newPage()
  await page.goto('/form-types')
  await expect(page.getByRole('heading', { name: 'Form Types', level: 1 })).toBeVisible()

  // As after 14 days without a visit: the session is gone, the old token is still sent.
  await context.clearCookies({ name: 'session' })
  await refusedToken(context)
  await page.getByRole('link', { name: 'Battery Types' }).first().click()
  await expect(page).toHaveURL(/\/auth\/login\?returnUrl=%2Fbattery-types$/)
  expect(await accessCookie(context)).toBeUndefined()

  await refusedToken(context)
  const list = page.waitForResponse((r) => /\/api\/tenants\/[^/]+\/forms(\?|$)/.test(r.url()))
  await page.goto(publicPage('/forms'))
  expect((await list).status()).toBe(200)
  await expect(page.getByRole('link', { name: 'Sign in' })).toBeVisible()
  await context.close()
})
