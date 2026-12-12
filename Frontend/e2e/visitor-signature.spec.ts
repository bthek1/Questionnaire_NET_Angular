import {
  test,
  expect,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
} from '@playwright/test'
import {
  BASE_URL,
  Cleanup,
  get,
  post,
  shoot,
  trackConsoleErrors,
  typeAnswer,
  uniqueName,
  type Entity,
} from './helpers'

// The anonymous signature: a random cookie per browser that the API stores with each event.

const surveyJson = {
  pages: [
    {
      name: 'p1',
      elements: [
        { type: 'text', name: 'name', title: 'Your name' },
        { type: 'text', name: 'city', title: 'City' },
      ],
    },
  ],
}

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

async function seedForm(request: APIRequestContext) {
  const type = await post<Entity>(request, '/form-types', {
    title: uniqueName('E2E Signature'),
    formJson: surveyJson,
  })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', {
    formTypeId: type.id,
    name: 'Signature run',
    isPublic: true,
  })
  cleanup.track('/forms', form.id)
  return form
}

async function visitor(browser: Browser) {
  const context = await browser.newContext({
    baseURL: BASE_URL,
    storageState: { cookies: [], origins: [] },
  })
  const page = await context.newPage()
  return { context, page, errors: trackConsoleErrors(page) }
}

// The 401 from /auth/me at startup is the expected signed-out answer.
const unexpected = (errors: string[]) => errors.filter((e) => !e.includes('401'))

const signature = async (context: BrowserContext) =>
  (await context.cookies()).filter((c) => c.name === 'visitor')

test('a visitor is told about the recording and keeps one signature until the submit', async ({
  browser,
  request,
}) => {
  const form = await seedForm(request)
  const { context, page, errors } = await visitor(browser)

  await page.goto(`/browse/${form.id}`)
  await expect(page.getByText('Each change you make in a form is recorded')).toBeVisible()
  expect(await signature(context)).toEqual([])
  await shoot(page, 'signature-notice-preview')

  await page.getByRole('button', { name: 'Start' }).click()
  await expect(page).toHaveURL(/\/take\/[0-9a-f-]{36}$/)
  await expect(page.getByText('Each change you make in a form is recorded')).toBeVisible()
  const first = await signature(context)
  expect(first).toHaveLength(1)
  expect(first[0]).toMatchObject({ httpOnly: true, sameSite: 'Strict' })

  const stored = page.waitForResponse(
    (r) => r.url().endsWith('/events') && r.request().method() === 'POST' && r.status() === 204,
  )
  await typeAnswer(page, 'Your name', 'Ada')
  await stored
  await shoot(page, 'signature-notice-take')
  await page.reload()
  await expect(page.getByRole('textbox', { name: 'Your name' })).toHaveValue('Ada')
  await typeAnswer(page, 'City', 'Perth')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()

  expect(await signature(context)).toEqual(first)
  expect(unexpected(errors)).toEqual([])
  await context.close()
})

test('two people fill in the same form at the same time and see who changed what', async ({
  browser,
  page,
  request,
}) => {
  const form = await seedForm(request)
  const [ada, bob] = [await visitor(browser), await visitor(browser)]
  const box = (p: typeof page, name: string) => p.getByRole('textbox', { name })
  const users = (p: typeof page) => p.getByTestId('history-user')
  // Both start from an empty form, so their first events want the same numbers.
  await Promise.all([ada, bob].map((v) => v.page.goto(`/take/${form.shareToken}`)))
  await Promise.all([
    typeAnswer(ada.page, 'Your name', 'Ada'),
    typeAnswer(bob.page, 'City', 'Perth'),
  ])

  for (const { page: p } of [ada, bob]) {
    await expect(box(p, 'Your name')).toHaveValue('Ada', { timeout: 15_000 })
    await expect(box(p, 'City')).toHaveValue('Perth', { timeout: 15_000 })
    await expect(p.getByTestId('history-users')).toContainText('You')
    await expect(p.getByTestId('history-users')).toContainText(/User [12]/)
    await expect(users(p).filter({ hasText: 'You' }).first()).toBeVisible()
    await expect(
      users(p)
        .filter({ hasText: /User [12]/ })
        .first(),
    ).toBeVisible()
  }
  await shoot(ada.page, 'shared-form-history')

  // A later change by the other person replaces the first answer, and keeps the history.
  await box(bob.page, 'Your name').clear()
  await typeAnswer(bob.page, 'Your name', 'Ada Lovelace')
  await expect(box(ada.page, 'Your name')).toHaveValue('Ada Lovelace', { timeout: 15_000 })

  await ada.page.getByRole('button', { name: 'Complete' }).click()
  await expect(ada.page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()
  await expect(bob.page.getByRole('heading', { name: 'Already submitted' })).toBeVisible({
    timeout: 15_000,
  })

  const stored = await get<{ answers: object }>(request, `/forms/${form.id}`)
  expect(stored.answers).toEqual({ name: 'Ada Lovelace', city: 'Perth' })
  await page.goto(`/forms/${form.id}/replay`)
  await expect(page.getByTestId('history-users').getByRole('listitem')).toHaveText([
    'User 1',
    'User 2',
  ])
  await shoot(page, 'shared-form-replay')
  // 409 is the refused batch that the page then renumbers and sends again.
  for (const v of [ada, bob]) {
    expect(unexpected(v.errors).filter((e) => !e.includes('409'))).toEqual([])
    await v.context.close()
  }
})

test('the owner sees which browser sent each event of a shared link', async ({
  browser,
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const form = await seedForm(request)
  for (const [label, value] of [
    ['Your name', 'Ada'],
    ['City', 'Perth'],
  ]) {
    const { context, page: visitorPage } = await visitor(browser)
    await visitorPage.goto(`/take/${form.shareToken}`)
    const stored = visitorPage.waitForResponse(
      (r) =>
        r.url().endsWith('/events') &&
        r.status() === 204 &&
        !!r.request().postData()?.includes(value),
    )
    await typeAnswer(visitorPage, label, value)
    await stored
    await context.close()
  }

  await page.goto(`/forms/${form.id}/replay`)
  const line = page.getByTestId('replay-browser')
  await expect(line).toContainText('2 browsers sent these events.')
  const code = async () => (await line.textContent())!.trim().slice(-8)
  const first = await code()
  expect(first).toMatch(/^[0-9a-f]{8}$/)
  const playback = page.getByRole('group', { name: 'Playback' })
  await playback.getByRole('button', { name: 'Forward' }).click()
  await expect(page.getByRole('textbox', { name: 'Your name' })).toHaveValue('Ada')
  expect(await code()).toBe(first)
  await playback.getByRole('button', { name: 'End' }).click()
  await expect(page.getByRole('textbox', { name: 'City' })).toHaveValue('Perth')
  expect(await code()).not.toBe(first)
  await shoot(page, 'signature-replay')

  await page.goto('/activity')
  const card = page
    .getByTestId('activity-group')
    .filter({ has: page.locator(`a[href="/forms/${form.id}/replay"]`) })
  await expect(card.getByTestId('activity-browser')).toHaveText('2 browsers')
  await shoot(page, 'signature-activity')
  expect(errors).toEqual([])
})
