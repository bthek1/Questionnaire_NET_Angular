import { test, expect, type Browser, type BrowserContext } from '@playwright/test'
import {
  answerStored,
  API,
  BASE_URL,
  Cleanup,
  fill,
  get,
  idFromUrl,
  post,
  shoot,
  trackConsoleErrors,
  typeAnswer,
  uniqueName,
  type Entity,
  publicPage,
} from './helpers'

// A form type is public or private. The forms of a private type are only for the users of the
// owner's organisation; those of a public type are for visitors and other organisations too.

// Fixed, as in auth.spec.ts, so runs do not pile up accounts in the dev database.
const OTHER = { email: 'e2e-other@example.com', password: 'e2e other password' }

const surveyJson = {
  pages: [{ name: 'p1', elements: [{ type: 'text', name: 'q1', title: 'Your name' }] }],
}

const cleanup = new Cleanup()
const contexts: BrowserContext[] = []
test.afterEach(async ({ request }) => {
  for (const context of contexts.splice(0)) await context.close()
  await cleanup.run(request)
})

async function signedOut(browser: Browser) {
  const context = await browser.newContext({
    baseURL: BASE_URL,
    storageState: { cookies: [], origins: [] },
  })
  contexts.push(context)
  return context
}

async function otherOrganisation(browser: Browser) {
  const context = await signedOut(browser)
  const registered = await context.request.post(`${API}/auth/register`, { data: OTHER })
  expect([200, 400], await registered.text()).toContain(registered.status())
  const login = await context.request.post(`${API}/auth/login?useCookies=true`, { data: OTHER })
  expect(login.status()).toBe(200)
  return context
}

test('a form of a private type opens only for the organisation, until the type is public', async ({
  browser,
  page,
}) => {
  const errors = trackConsoleErrors(page)
  const title = uniqueName('E2E Private')
  await page.goto('/form-types/new')
  await fill(page.getByLabel('Title'), title)
  await page.getByRole('radio', { name: 'Private' }).check()
  await shoot(page, 'private-new-type')
  await page.getByRole('button', { name: 'Create & Open Editor' }).click()
  await expect(page).toHaveURL(/\/form-types\/[^/]+\/json$/)
  const typeId = idFromUrl(page, /form-types\/([^/]+)\/json/)
  cleanup.track('/form-types', typeId)
  const access = page.getByLabel('Access')
  await expect(access).toHaveValue('private')
  await shoot(page, 'private-builder')
  await page.request.patch(`${API}/form-types/${typeId}`, { data: { formJson: surveyJson } })

  await page.goto(`/form-types?search=${encodeURIComponent(title)}`)
  const row = page.getByRole('row').filter({ hasText: title })
  const toggle = row.getByRole('switch', { name: `Public access to ${title}` })
  await expect(toggle).not.toBeChecked()
  await expect(row).toContainText('Private')
  await shoot(page, 'private-type-list')
  for (const [checked, label] of [
    [true, 'Public'],
    [false, 'Private'],
  ] as const) {
    const saved = page.waitForResponse((r) => r.request().method() === 'PATCH')
    await toggle.click()
    expect((await saved).status()).toBe(200)
    await expect(row).toContainText(label)
    await page.reload()
    await expect(toggle).toBeChecked({ checked })
    await shoot(page, `type-list-${label.toLowerCase()}`)
  }

  await page.goto(`/forms/new?typeId=${typeId}`)
  await expect(page.getByText('Only signed-in users of your organisation')).toBeVisible()
  await expect(page.getByText('Anyone can')).toHaveCount(0)
  await shoot(page, 'private-deploy')
  await page.getByRole('button', { name: 'Create', exact: true }).click()
  await expect(page).toHaveURL(/\/forms$/)
  await expect(page.getByRole('row').filter({ hasText: title })).toContainText('Private')
  await shoot(page, 'private-form-list')
  const forms = await get<{ items: Entity[] }>(page.request, `/forms?formTypeId=${typeId}`)
  const take = publicPage(`/take/${forms.items[0].shareToken}`)

  const visitor = await (await signedOut(browser)).newPage()
  const other = await (await otherOrganisation(browser)).newPage()
  for (const outsider of [visitor, other]) {
    await outsider.goto(take)
    await expect(outsider.getByText('Form not found.')).toBeVisible()
  }
  await expect(other.getByRole('link', { name: 'sign in' })).toHaveCount(0)
  await expect(visitor.getByRole('link', { name: 'sign in', exact: true })).toHaveAttribute(
    'href',
    `/login?returnUrl=${encodeURIComponent(take)}`,
  )
  await shoot(visitor, 'private-not-found')
  await visitor.goto(publicPage(`/forms?search=${encodeURIComponent(title)}`))
  await expect(visitor.getByText('Nothing matches these filters.')).toBeVisible()
  await visitor.goto(publicPage('/forms/new'))
  await expect(visitor.getByLabel('Form Type')).toBeVisible()
  await expect(visitor.getByRole('option', { name: title })).toHaveCount(0)

  await page.goto(take)
  await expect(page.getByRole('textbox', { name: 'Your name' })).toBeVisible()

  await page.goto(`/form-types/${typeId}/json`)
  await access.selectOption('public')
  await expect(page.getByText('Anyone can create forms of this type')).toBeVisible()
  await expect(access).toBeEnabled()
  await visitor.goto(take)
  await typeAnswer(visitor, 'Your name', 'Ada')
  await visitor.getByRole('button', { name: 'Complete' }).click()
  await expect(visitor.getByRole('heading', { name: 'Thank you!' })).toBeVisible()
  expect(errors).toEqual([])
})

test('a user of another organisation creates and completes a form of a public type', async ({
  browser,
  request,
}) => {
  const title = uniqueName('E2E Public')
  const type = await post<Entity>(request, '/form-types', { title, formJson: surveyJson })
  cleanup.track('/form-types', type.id)
  const page = await (await otherOrganisation(browser)).newPage()
  const errors = trackConsoleErrors(page)

  // Not among the own types, only on the public page of the organisation that owns it.
  await page.goto('/forms/new')
  await expect(page.getByLabel('Form Type')).toBeVisible()
  await expect(page.getByRole('option', { name: title })).toHaveCount(0)
  await page.goto(publicPage('/forms/new'))
  await page.getByLabel('Form Type').selectOption({ label: title })
  await page.getByRole('button', { name: 'Create', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`${publicPage('/forms')}$`))
  const row = page.getByRole('row').filter({ hasText: title })
  await expect(row.getByRole('button', { name: 'Rename' })).toBeVisible()
  await shoot(page, 'public-other-organisation')
  await row.getByRole('link', { name: 'Open', exact: true }).click()
  await typeAnswer(page, 'Your name', 'Grace')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()

  const forms = await get<{ items: { answers: object }[] }>(request, `/forms?formTypeId=${type.id}`)
  expect(forms.items.map((f) => f.answers)).toEqual([{ q1: 'Grace' }])
  expect(errors).toEqual([])
})

test('a visitor who has the form open cannot submit after the type becomes private', async ({
  browser,
  request,
}) => {
  const title = uniqueName('E2E Switched')
  const type = await post<Entity>(request, '/form-types', { title, formJson: surveyJson })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', { formTypeId: type.id })
  const page = await (await signedOut(browser)).newPage()
  await page.goto(publicPage(`/take/${form.shareToken}`))
  const stored = answerStored(page, 'Ada')
  await typeAnswer(page, 'Your name', 'Ada')
  await stored

  const res = await request.patch(`${API}/form-types/${type.id}`, { data: { isPublic: false } })
  expect(res.status()).toBe(200)
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByText('Something went wrong submitting your response.')).toBeVisible()
  await shoot(page, 'private-switched-while-open')
  await page.reload()
  await expect(page.getByText('Form not found.')).toBeVisible()

  const own = await get<{ submittedAt: string | null }>(request, `/forms/${form.id}`)
  expect(own.submittedAt).toBeNull()
  const events = await get<{ command: string }[]>(request, `/forms/${form.id}/commands`)
  expect(events.map((e) => e.command)).toEqual(['StartForm', 'ChangeAnswer'])
})

test('a private form type makes its battery private', async ({ browser, page, request }) => {
  const titles = [uniqueName('E2E Open slot'), uniqueName('E2E Private slot')]
  const ids: string[] = []
  for (const [i, title] of titles.entries()) {
    const body = { title, formJson: surveyJson, isPublic: i === 0 }
    const type = await post<Entity>(request, '/form-types', body)
    cleanup.track('/form-types', type.id)
    ids.push(type.id)
  }
  const batteryType = await post<Entity>(request, '/battery-types', {
    title: uniqueName('E2E Private battery'),
    formTypeIds: ids,
  })
  cleanup.track('/battery-types', batteryType.id)
  const battery = await post<Entity>(request, '/batteries', { batteryTypeId: batteryType.id })
  cleanup.track('/batteries', battery.id)

  const errors = trackConsoleErrors(page)
  await page.goto(`/battery-types/${batteryType.id}`)
  await expect(page.getByText('A battery with a private form type is private')).toBeVisible()
  await shoot(page, 'private-battery-type')
  await page.goto(`/batteries/${battery.id}`)
  await expect(page.getByText('this link works only for')).toBeVisible()
  await shoot(page, 'private-battery')

  const visitor = await (await signedOut(browser)).newPage()
  await visitor.goto(publicPage(`/take-battery/${battery.shareToken}`))
  await expect(visitor.getByText('Battery not found.')).toBeVisible()
  await page.goto(publicPage(`/take-battery/${battery.shareToken}`))
  await expect(page.getByText('Survey 1 of 2')).toBeVisible()
  expect(errors).toEqual([])
})
