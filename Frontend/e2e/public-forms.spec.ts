import { test, expect, type APIRequestContext, type Browser } from '@playwright/test'
import {
  API,
  BASE_URL,
  Cleanup,
  fill,
  get,
  post,
  shoot,
  trackConsoleErrors,
  typeAnswer,
  uniqueName,
  type Entity,
} from './helpers'

// Public forms: the owner lists a form, and visitors without an account complete it.

const surveyJson = {
  pages: [
    {
      name: 'p1',
      elements: [
        { type: 'text', name: 'q1', title: 'Your name' },
        { type: 'comment', name: 'q2', title: 'What should we improve?' },
      ],
    },
  ],
}

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

// The suite's browser is signed in as the owner; a visitor gets a browser with no session.
async function visitor(browser: Browser) {
  const context = await browser.newContext({
    baseURL: BASE_URL,
    storageState: { cookies: [], origins: [] },
  })
  const page = await context.newPage()
  return { page, errors: trackConsoleErrors(page) }
}

// The 401 from /auth/me at startup is the expected signed-out answer.
const unexpected = (errors: string[]) => errors.filter((e) => !e.includes('401'))

async function seed(request: APIRequestContext, label: string, isPublic: boolean) {
  const title = uniqueName(label)
  const type = await post<Entity>(request, '/form-types', { title, formJson: surveyJson })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', {
    formTypeId: type.id,
    name: 'Spring survey',
    isPublic,
  })
  return { ...form, title, formTypeId: type.id }
}

test('the owner deploys a public form, makes it private and public again', async ({
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const title = uniqueName('E2E Public')
  const type = await post<Entity>(request, '/form-types', { title, formJson: surveyJson })
  cleanup.track('/form-types', type.id)

  await page.goto(`/forms/new?typeId=${type.id}`)
  await fill(page.getByLabel('Name (optional)'), 'Spring survey')
  await expect(page.getByLabel('Open to everyone')).toBeChecked()
  await shoot(page, 'public-deploy')
  await page.getByRole('button', { name: 'Create', exact: true }).click()
  await expect(page).toHaveURL(/\/forms$/)

  const row = page.getByRole('row').filter({ hasText: title })
  await expect(row.getByTestId('public-badge')).toHaveText('Public')
  await shoot(page, 'public-owner-list')

  await row.getByRole('button', { name: 'Make private' }).click()
  await expect(row.getByTestId('public-badge')).toHaveCount(0)

  await row.getByRole('button', { name: 'Make public' }).click()
  const dialog = page.getByRole('dialog', { name: 'Make this form public?' })
  await expect(dialog).toContainText('Anyone can open and fill in the form')
  await shoot(page, 'public-confirm')
  await dialog.getByRole('button', { name: 'Make public' }).click()
  await expect(row.getByTestId('public-badge')).toHaveText('Public')
  expect(errors).toEqual([])
})

test('a visitor gets from the root to a preview without an account', async ({
  browser,
  request,
}) => {
  const open = await seed(request, 'E2E Open', true)
  const hidden = await seed(request, 'E2E Hidden', false)
  const { page, errors } = await visitor(browser)

  await page.goto('/')
  await expect(page).toHaveURL(/\/forms$/)
  await expect(page.getByRole('link', { name: 'Sign in' })).toBeVisible()
  await page.getByRole('link', { name: open.title }).click()
  await expect(page.getByRole('heading', { name: open.title })).toBeVisible()
  await expect(page.getByText('What should we improve?')).toBeVisible()
  await shoot(page, 'public-preview')
  expect(unexpected(errors)).toEqual([])

  await page.goto(`/browse/${hidden.id}`)
  await expect(page.getByText('Form not found.')).toBeVisible()
  await page.context().close()
})

test('a visitor sees every form and battery with its status, but cannot open or rename them', async ({
  browser,
  request,
}) => {
  const hidden = await seed(request, 'E2E Hidden', false)
  const open = await seed(request, 'E2E Open', true)
  const batteryType = await post<Entity>(request, '/battery-types', {
    title: uniqueName('E2E Battery'),
    formTypeIds: [hidden.formTypeId, open.formTypeId],
  })
  cleanup.track('/battery-types', batteryType.id)
  const battery = await post<Entity & { forms: { shareToken: string }[] }>(request, '/batteries', {
    batteryTypeId: batteryType.id,
    name: 'Cohort A',
  })
  cleanup.track('/batteries', battery.id)
  for (const token of [hidden.shareToken, battery.forms[0].shareToken]) {
    const res = await request.patch(`${API}/forms/by-token/${token}/submit`, {
      data: { answers: { q1: 'Ada' } },
    })
    expect(res.status()).toBe(200)
  }

  const { page, errors } = await visitor(browser)
  await page.goto('/batteries')
  const header = page.getByRole('navigation')
  await header.getByRole('link', { name: 'Forms', exact: true }).click()
  await expect(page).toHaveURL(/\/forms$/)
  // The deployed private form and its battery slot.
  const hiddenRows = page.getByRole('row').filter({ hasText: hidden.title })
  await expect(hiddenRows).toHaveCount(2)
  await expect(hiddenRows.getByText('Submitted')).toHaveCount(2)
  await expect(hiddenRows.getByRole('link')).toHaveCount(0)
  const openRow = page
    .getByRole('row')
    .filter({ hasText: open.title })
    .filter({ hasText: 'Spring' })
  await expect(openRow).toContainText('Pending')
  await expect(openRow.getByRole('link', { name: 'Preview' })).toHaveAttribute(
    'href',
    `/browse/${open.id}`,
  )
  await shoot(page, 'visitor-forms')

  await header.getByRole('link', { name: 'Batteries' }).click()
  const batteryRow = page.getByRole('row').filter({ hasText: batteryType.title })
  await expect(batteryRow).toContainText('Cohort A')
  await expect(batteryRow).toContainText('In progress')
  await expect(batteryRow).toContainText('1 of 2')
  await shoot(page, 'visitor-batteries')
  expect(unexpected(errors)).toEqual([])
  await page.context().close()
})

test('two visitors complete the same public form and only the owner sees both', async ({
  browser,
  page: ownerPage,
  request,
}) => {
  const open = await seed(request, 'E2E Shared', true)

  for (const name of ['Ada', 'Bob']) {
    const { page, errors } = await visitor(browser)
    await page.goto(`/browse/${open.id}`)
    await page.getByRole('button', { name: 'Start' }).click()
    await expect(page).toHaveURL(/\/take\/[0-9a-f-]{36}$/)
    expect(page.url()).not.toContain(open.shareToken)
    // Nothing from the visitor before.
    await expect(page.getByRole('textbox', { name: 'Your name' })).toHaveValue('')
    await typeAnswer(page, 'Your name', name)
    await page.getByRole('button', { name: 'Complete' }).click()
    await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()
    await shoot(page, 'public-thank-you')
    await page.getByRole('link', { name: 'See more forms' }).click()
    // Still open for the next visitor.
    await expect(page.getByRole('link', { name: open.title })).toBeVisible()
    expect(unexpected(errors)).toEqual([])
    await page.context().close()
  }

  const forms = await get<{
    items: { formTypeId: string; isPublicResponse: boolean; answers: object }[]
  }>(request, '/forms')
  const answers = forms.items.filter((f) => f.isPublicResponse && f.formTypeId === open.formTypeId)
  expect(answers.map((f) => f.answers)).toEqual([{ q1: 'Bob' }, { q1: 'Ada' }])

  await ownerPage.goto('/forms')
  const rows = ownerPage.getByRole('row').filter({ hasText: open.title })
  await expect(rows.getByText('Public response')).toHaveCount(2)
  await expect(rows.getByText('Submitted')).toHaveCount(2)
  await shoot(ownerPage, 'public-owner-responses')
})

test('a form made private while a visitor reads the preview cannot be started', async ({
  browser,
  request,
}) => {
  const open = await seed(request, 'E2E Closing', true)
  const { page } = await visitor(browser)
  await page.goto(`/browse/${open.id}`)
  await expect(page.getByText('Your name')).toBeVisible()

  const res = await request.patch(`${API}/forms/${open.id}`, { data: { isPublic: false } })
  expect(res.status()).toBe(200)
  await page.getByRole('button', { name: 'Start' }).click()

  await expect(page.getByRole('alert')).toHaveText('Form not found.')
  await expect(page).toHaveURL(new RegExp(`/browse/${open.id}$`))
  await shoot(page, 'public-start-refused')
  await page.context().close()
})

test('a signed-in user can start an open form', async ({ page, request }) => {
  const open = await seed(request, 'E2E Signed in', true)
  // An old link to the visitor list now opens the one list, with the owner's actions.
  await page.goto('/instances/forms')
  await expect(page).toHaveURL(/\/forms$/)
  const row = page.getByRole('row').filter({ hasText: open.title })
  await expect(row.getByRole('button', { name: 'Delete' })).toBeVisible()

  await page.goto(`/browse/${open.id}`)
  await page.getByRole('button', { name: 'Start' }).click()
  await expect(page).toHaveURL(/\/take\//)
  await expect(page.getByTestId('signed-in-email')).toBeVisible()
})

test('a visitor creates, renames and completes a form', async ({ browser, request }) => {
  const title = uniqueName('E2E Visitor')
  const type = await post<Entity>(request, '/form-types', { title, formJson: surveyJson })
  cleanup.track('/form-types', type.id)
  const { page, errors } = await visitor(browser)

  await page.goto('/forms')
  await page.getByRole('link', { name: '+ New Form' }).click()
  await page.getByLabel('Form Type').selectOption({ label: title })
  await fill(page.getByLabel('Name (optional)'), 'First name')
  await shoot(page, 'visitor-new-form')
  await page.getByRole('button', { name: 'Create', exact: true }).click()
  await expect(page).toHaveURL(/\/forms$/)

  const row = page.getByRole('row').filter({ hasText: title })
  await row.getByRole('button', { name: 'Rename' }).click()
  const dialog = page.getByRole('dialog', { name: 'Rename form' })
  await fill(dialog.getByLabel('Name'), 'Second name')
  await shoot(page, 'visitor-rename')
  await dialog.getByRole('button', { name: 'Save' }).click()
  await expect(row).toContainText('Second name')
  await expect(page.getByRole('button', { name: /delete/i })).toHaveCount(0)

  // Another visitor sees the row but has no key to it.
  const stranger = await visitor(browser)
  await stranger.page.goto('/forms')
  const theirRow = stranger.page.getByRole('row').filter({ hasText: title })
  await expect(theirRow).toContainText('Second name')
  await expect(theirRow.getByRole('button')).toHaveCount(0)
  await expect(theirRow.getByRole('link')).toHaveCount(0)
  await stranger.page.context().close()

  // The key survives a reload.
  await page.reload()
  await expect(row.getByRole('link', { name: 'Open' })).toBeVisible()
  await shoot(page, 'visitor-own-form')
  await row.getByRole('link', { name: 'Open' }).click()
  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()
  await page.getByRole('link', { name: 'See more forms' }).click()
  await expect(row).toContainText('Submitted')
  await expect(row.getByRole('link', { name: 'Open' })).toHaveCount(0)
  await expect(row.getByRole('button', { name: 'Rename' })).toHaveCount(0)
  expect(unexpected(errors)).toEqual([])
  await page.context().close()

  const forms = await get<{ items: { formTypeId: string; answers: object }[] }>(request, '/forms')
  expect(forms.items.filter((f) => f.formTypeId === type.id).map((f) => f.answers)).toEqual([
    { q1: 'Ada' },
  ])
})

test('a visitor creates a battery and fills in its first form', async ({ browser, request }) => {
  const type = await post<Entity>(request, '/form-types', {
    title: uniqueName('E2E Slot'),
    formJson: surveyJson,
  })
  cleanup.track('/form-types', type.id)
  const title = uniqueName('E2E Visitor Battery')
  const batteryType = await post<Entity>(request, '/battery-types', {
    title,
    formTypeIds: [type.id, type.id],
  })
  cleanup.track('/battery-types', batteryType.id)
  const { page, errors } = await visitor(browser)

  await page.goto('/batteries')
  await page.getByRole('link', { name: '+ New Battery' }).click()
  await page.getByLabel('Battery Type').selectOption({ label: title })
  await shoot(page, 'visitor-new-battery')
  await page.getByRole('button', { name: 'Create', exact: true }).click()
  await expect(page).toHaveURL(/\/batteries$/)

  const row = page.getByRole('row').filter({ hasText: title })
  await row.getByRole('button', { name: 'Rename' }).click()
  const dialog = page.getByRole('dialog', { name: 'Rename battery' })
  await fill(dialog.getByLabel('Name'), 'Cohort B')
  await dialog.getByRole('button', { name: 'Save' }).click()
  await expect(row).toContainText('Cohort B')
  await shoot(page, 'visitor-own-battery')

  await row.getByRole('link', { name: 'Open' }).click()
  await expect(page.getByText('Survey 1 of 2')).toBeVisible()
  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByText('Survey 2 of 2')).toBeVisible()
  await page.goto('/batteries')
  await expect(row).toContainText('1 of 2')
  expect(unexpected(errors)).toEqual([])
  await page.context().close()

  const batteries = await get<{ items: { id: string; batteryTypeId: string }[] }>(
    request,
    '/batteries',
  )
  for (const b of batteries.items.filter((b) => b.batteryTypeId === batteryType.id))
    cleanup.track('/batteries', b.id)
})
