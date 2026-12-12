import { test, expect, type APIRequestContext, type Browser } from '@playwright/test'
import {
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
  await page.getByLabel('Show in the public list').check()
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
  await expect(dialog).toContainText('Anyone can see the form and its name')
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
  await expect(page).toHaveURL(/\/browse$/)
  await expect(page.getByRole('link', { name: 'Sign in' })).toBeVisible()
  const card = page.getByTestId('open-form').filter({ hasText: open.title })
  await expect(card).toContainText('Spring survey')
  await expect(page.getByText(hidden.title)).toHaveCount(0)
  await shoot(page, 'public-browse')

  await card.click()
  await expect(page.getByRole('heading', { name: open.title })).toBeVisible()
  await expect(page.getByText('What should we improve?')).toBeVisible()
  await shoot(page, 'public-preview')
  expect(unexpected(errors)).toEqual([])

  await page.goto(`/browse/${hidden.id}`)
  await expect(page.getByText('Form not found.')).toBeVisible()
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
    await page.getByRole('link', { name: 'See more open forms' }).click()
    // Still open for the next visitor.
    await expect(page.getByTestId('open-form').filter({ hasText: open.title })).toBeVisible()
    expect(unexpected(errors)).toEqual([])
    await page.context().close()
  }

  const forms = await get<{ formTypeId: string; isPublicResponse: boolean; answers: object }[]>(
    request,
    '/forms',
  )
  const answers = forms.filter((f) => f.isPublicResponse && f.formTypeId === open.formTypeId)
  expect(answers.map((f) => f.answers)).toEqual([{ q1: 'Bob' }, { q1: 'Ada' }])

  await ownerPage.goto('/forms')
  const rows = ownerPage.getByRole('row').filter({ hasText: open.title })
  await expect(rows.getByText('Public response')).toHaveCount(2)
  await expect(rows.getByText('Submitted')).toHaveCount(2)
  await shoot(ownerPage, 'public-owner-responses')
})
