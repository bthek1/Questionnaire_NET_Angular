import { test, expect, type APIRequestContext, type Browser } from '@playwright/test'
import {
  answerOldLink,
  answerStored,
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
  publicApi,
  publicPage,
} from './helpers'

// Forms of public types are open: visitors without an account fill in the one form together until it is
// submitted. Then only the owner reads the answers.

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

// The 401 from /auth/token at startup is the expected signed-out answer.
const unexpected = (errors: string[]) => errors.filter((e) => !e.includes('401'))

async function seed(request: APIRequestContext, label: string) {
  const title = uniqueName(label)
  const type = await post<Entity>(request, '/form-types', { title, formJson: surveyJson })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', { formTypeId: type.id, name: 'Spring survey' })
  return { ...form, title, formTypeId: type.id }
}

test('the owner deploys a form without choosing who can open it', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const title = uniqueName('E2E Deploy')
  const type = await post<Entity>(request, '/form-types', { title, formJson: surveyJson })
  cleanup.track('/form-types', type.id)

  await page.goto(`/forms/new?typeId=${type.id}`)
  await fill(page.getByLabel('Name (optional)'), 'Spring survey')
  await expect(page.getByText('Anyone can open this form')).toBeVisible()
  await expect(page.getByRole('checkbox')).toHaveCount(0)
  await shoot(page, 'shared-deploy')
  await page.getByRole('button', { name: 'Create', exact: true }).click()
  // An old link to the list.
  await expect(page).toHaveURL(/\/forms$/)
  await page.goto('/instances/forms')
  await expect(page).toHaveURL(/\/forms$/)

  const row = page.getByRole('row').filter({ hasText: title })
  await expect(row.getByRole('button', { name: 'Delete' })).toBeVisible()
  await expect(row.getByText(/public|private/i)).toHaveCount(0)
  await shoot(page, 'shared-owner-list')
  expect(errors).toEqual([])
})

test('visitors fill in one form together, and only the owner reads the answers', async ({
  browser,
  page: ownerPage,
  request,
}) => {
  const form = await seed(request, 'E2E Shared')
  const ada = await visitor(browser)
  await ada.page.goto(publicPage('/forms'))
  const row = ada.page.getByRole('row').filter({ hasText: form.title })
  await row.getByRole('link', { name: 'Open', exact: true }).click()
  await expect(ada.page).toHaveURL(new RegExp(`/take/${form.shareToken}$`))
  const stored = answerStored(ada.page, 'Ada')
  await typeAnswer(ada.page, 'Your name', 'Ada')
  await stored
  await ada.page.context().close()

  const bob = await visitor(browser)
  await bob.page.goto(publicPage('/forms'))
  const bobsRow = bob.page.getByRole('row').filter({ hasText: form.title })
  await expect(bobsRow).toContainText('In progress')
  await bobsRow.getByRole('link', { name: 'Open', exact: true }).click()
  // The answer of the visitor before.
  await expect(bob.page.getByRole('textbox', { name: 'Your name' })).toHaveValue('Ada')
  await typeAnswer(bob.page, 'What should we improve?', 'More tea')
  await shoot(bob.page, 'shared-second-visitor')
  await bob.page.getByRole('button', { name: 'Complete' }).click()
  await expect(bob.page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()
  await bob.page.getByRole('link', { name: 'See more forms' }).click()
  await expect(bobsRow).toContainText('Submitted')
  await expect(bobsRow.getByRole('link')).toHaveCount(0)
  // A link from before links named the organisation.
  await answerOldLink(bob.page, form.shareToken)
  await bob.page.goto(`/take/${form.shareToken}`)
  await expect(bob.page).toHaveURL(new RegExp(publicPage(`/take/${form.shareToken}$`)))
  await expect(bob.page.getByRole('heading', { name: 'Already submitted' })).toBeVisible()
  const blank = await get<{ answers: object }>(
    bob.page.request,
    publicApi(`/forms/by-token/${form.shareToken}`),
  )
  expect(blank.answers).toEqual({})
  expect(unexpected([...ada.errors, ...bob.errors])).toEqual([])
  await bob.page.context().close()

  const own = await get<{ answers: object }>(request, `/forms/${form.id}`)
  expect(own.answers).toEqual({ q1: 'Ada', q2: 'More tea' })
  await ownerPage.goto('/forms')
  await expect(ownerPage.getByRole('row').filter({ hasText: form.title })).toHaveCount(1)
})

test('a visitor sees every public form and battery with its status, and opens only unsubmitted forms', async ({
  browser,
  request,
}) => {
  const done = await seed(request, 'E2E Done')
  const open = await seed(request, 'E2E Open')
  const batteryType = await post<Entity>(request, '/battery-types', {
    title: uniqueName('E2E Battery'),
    formTypeIds: [done.formTypeId, open.formTypeId],
  })
  cleanup.track('/battery-types', batteryType.id)
  const battery = await post<Entity & { forms: { shareToken: string }[] }>(request, '/batteries', {
    batteryTypeId: batteryType.id,
    name: 'Cohort A',
  })
  cleanup.track('/batteries', battery.id)
  for (const token of [done.shareToken, battery.forms[0].shareToken]) {
    const res = await request.patch(`${API}${publicApi(`/forms/by-token/${token}/submit`)}`, {
      data: { answers: { q1: 'Ada' } },
    })
    expect(res.status()).toBe(200)
  }

  const { page, errors } = await visitor(browser)
  await page.goto(publicPage('/forms'))
  await expect(page.getByRole('link', { name: 'Sign in' })).toBeVisible()
  const header = page.getByRole('navigation')
  // The deployed form and its battery slot.
  const doneRows = page.getByRole('row').filter({ hasText: done.title })
  await expect(doneRows).toHaveCount(2)
  await expect(doneRows.getByText('Submitted')).toHaveCount(2)
  await expect(doneRows.getByRole('link')).toHaveCount(0)
  const openRow = page
    .getByRole('row')
    .filter({ hasText: open.title })
    .filter({ hasText: 'Spring' })
  await expect(openRow).toContainText('Pending')
  await expect(openRow.getByRole('link', { name: 'Open', exact: true })).toHaveAttribute(
    'href',
    publicPage(`/take/${open.shareToken}`),
  )
  await expect(openRow.getByRole('button')).toHaveCount(0)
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

test('a visitor creates, renames and completes a form', async ({ browser, request }) => {
  const title = uniqueName('E2E Visitor')
  const type = await post<Entity>(request, '/form-types', { title, formJson: surveyJson })
  cleanup.track('/form-types', type.id)
  const { page, errors } = await visitor(browser)

  await page.goto(publicPage('/forms'))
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

  // Another visitor can open the form but not rename it.
  const stranger = await visitor(browser)
  await stranger.page.goto(publicPage('/forms'))
  const theirRow = stranger.page.getByRole('row').filter({ hasText: title })
  await expect(theirRow).toContainText('Second name')
  await expect(theirRow.getByRole('button')).toHaveCount(0)
  await expect(theirRow.getByRole('link', { name: 'Open', exact: true })).toBeVisible()
  await stranger.page.context().close()

  // The right to rename survives a reload.
  await page.reload()
  await expect(row.getByRole('button', { name: 'Rename' })).toBeVisible()
  await shoot(page, 'visitor-own-form')
  await row.getByRole('link', { name: 'Open', exact: true }).click()
  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()
  await page.getByRole('link', { name: 'See more forms' }).click()
  await expect(row).toContainText('Submitted')
  await expect(row.getByRole('link', { name: 'Open', exact: true })).toHaveCount(0)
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

  await page.goto(publicPage('/batteries'))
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

  await row.getByRole('link', { name: 'Open', exact: true }).click()
  await expect(page.getByText('Survey 1 of 2')).toBeVisible()
  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByText('Survey 2 of 2')).toBeVisible()
  await page.goto(publicPage('/batteries'))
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
