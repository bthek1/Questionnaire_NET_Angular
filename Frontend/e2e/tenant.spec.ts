import { expect, test, type BrowserContext } from '@playwright/test'
import {
  API,
  Cleanup,
  E2E_COLLEAGUE,
  E2E_OWNER,
  fill,
  post,
  shoot,
  trackConsoleErrors,
  uniqueName,
  type Entity,
} from './helpers'

// Two users of one tenant, each in their own browser session.

const cleanup = new Cleanup()
let colleague: BrowserContext

test.beforeEach(async ({ browser }) => {
  colleague = await browser.newContext({ storageState: { cookies: [], origins: [] } })
  const login = await colleague.request.post(`${API}/auth/login?useCookies=true`, {
    data: E2E_COLLEAGUE,
  })
  expect(
    login.status(),
    `Create the account once, with the password from e2e/helpers.ts: just net-create-user ${E2E_COLLEAGUE.email} ${E2E_OWNER.email}`,
  ).toBe(200)
})

test.afterEach(async ({ request }) => {
  await colleague.close()
  await cleanup.run(request)
})

const formJson = (title: string) => ({
  pages: [{ name: 'p1', elements: [{ type: 'text', name: 'q1', title }] }],
})

test('a colleague edits a form type and the owner sees the change', async ({ page, request }) => {
  const title = uniqueName('E2E Shared type')
  const type = await post<Entity>(request, '/form-types', { title, formJson: formJson('Before') })
  cleanup.track('/form-types', type.id)

  const theirs = await colleague.newPage()
  const errors = [trackConsoleErrors(page), trackConsoleErrors(theirs)]
  await theirs.goto(`/form-types?search=${encodeURIComponent(title)}`)
  await theirs
    .getByRole('row')
    .filter({ hasText: title })
    .getByRole('link', { name: 'Edit' })
    .click()
  await expect(theirs.getByTestId('survey-preview').getByText('Before')).toBeVisible()
  await theirs.getByTestId('element-expand-btn-0').click()
  await theirs.getByTestId('element-title-input-0').fill('After')
  await theirs.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(theirs.getByText('Saved successfully.')).toBeVisible()

  await page.goto(`/form-types/${type.id}/json`)
  await expect(page.getByTestId('survey-preview').getByText('After')).toBeVisible()
  expect(errors.flat()).toEqual([])
})

test('a colleague edits a battery type and the owner sees the change', async ({
  page,
  request,
}) => {
  const slots = [uniqueName('E2E Shared slot A'), uniqueName('E2E Shared slot B')]
  const types: Entity[] = []
  for (const title of slots) {
    types.push(await post<Entity>(request, '/form-types', { title, formJson: formJson(title) }))
    cleanup.track('/form-types', types.at(-1)!.id)
  }
  const batteryType = await post<Entity>(request, '/battery-types', {
    title: uniqueName('E2E Shared battery type'),
    formTypeIds: [types[0].id],
  })
  cleanup.track('/battery-types', batteryType.id)

  const theirs = await colleague.newPage()
  const errors = [trackConsoleErrors(page), trackConsoleErrors(theirs)]
  await theirs.goto(`/battery-types/${batteryType.id}`)
  const rows = theirs.locator('form .space-y-1 > div')
  await expect(rows).toHaveCount(1)
  await theirs.locator('#add-type-select').selectOption({ label: slots[1] })
  await expect(rows).toHaveCount(2)
  await theirs.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(theirs).toHaveURL(/\/battery-types$/)

  await page.goto(`/battery-types/${batteryType.id}`)
  await expect(page.locator('form .space-y-1 > div')).toHaveText([
    new RegExp(slots[0]),
    new RegExp(slots[1]),
  ])
  expect(errors.flat()).toEqual([])
})

test('the owner renames the organisation, and the colleague sees the new name', async ({
  page,
}) => {
  const theirs = await colleague.newPage()
  const errors = [trackConsoleErrors(page), trackConsoleErrors(theirs)]
  // As long as a name may be, to check that it does not break the header.
  const name = uniqueName('E2E Organisation with a long name').padEnd(256, ' and more')
  await page.goto('/account')
  const input = page.getByLabel('Name', { exact: true })
  await expect(input).not.toHaveValue('')
  const before = await input.inputValue()
  const users = page.getByTestId('organisation-users')
  await expect(users).toContainText(E2E_OWNER.email)
  await expect(users).toContainText(E2E_COLLEAGUE.email)

  await fill(input, '')
  await page.getByRole('button', { name: 'Rename' }).click()
  await expect(page.getByText('Enter a name.')).toBeVisible()
  try {
    await input.fill(name)
    await page.getByRole('button', { name: 'Rename' }).click()
    await expect(page.getByText('Organisation renamed.')).toBeVisible()
    await expect(page.getByTestId('tenant-name')).toHaveText(name.trim())
    await shoot(page, 'account-organisation-long')

    await page.reload()
    await expect(page.getByTestId('tenant-name')).toHaveText(name.trim())
    await page.setViewportSize({ width: 390, height: 900 })
    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
    )
    expect(overflow).toBe(0)
    await page.setViewportSize({ width: 1280, height: 900 })

    await input.fill('Acme Research')
    await page.getByRole('button', { name: 'Rename' }).click()
    await expect(page.getByTestId('tenant-name')).toHaveText('Acme Research')
    await shoot(page, 'account-organisation')
    await theirs.goto('/form-types')
    await expect(theirs.getByTestId('tenant-name')).toHaveText('Acme Research')
  } finally {
    const res = await page.request.patch(`${API}/auth/tenant`, { data: { name: before } })
    expect(res.status()).toBe(200)
  }
  expect(errors.flat()).toEqual([])
})
