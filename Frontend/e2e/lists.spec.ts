import { expect, test, type Page } from '@playwright/test'
import {
  API,
  BASE_URL,
  Cleanup,
  post,
  shoot,
  trackConsoleErrors,
  uniqueName,
  type Entity,
  publicApi,
  publicPage,
} from './helpers'

const cleanup = new Cleanup()
let errors: string[]

test.beforeEach(({ page }) => {
  errors = trackConsoleErrors(page)
})

test.afterEach(async ({ request }) => {
  await cleanup.run(request)
  expect(errors).toEqual([])
})

const range = (page: Page) => page.getByTestId('page-range')
// The search waits for a pause in typing. On a database that holds only this test's rows the
// range is right before it runs, and it would then undo a click on Next.
async function search(page: Page, text: string) {
  await page.getByRole('searchbox').fill(text)
  await expect(page).toHaveURL((url) => url.searchParams.get('search') === text)
}

const names = (page: Page, column: number) =>
  page.locator('tbody tr').locator(`td:nth-child(${column})`).allInnerTexts()

test('the owner searches, orders, pages and filters the forms', async ({ page, request }) => {
  const title = uniqueName('Paging 100%')
  const type = await post<Entity>(request, '/form-types', { title })
  cleanup.track('/form-types', type.id)
  for (let i = 1; i <= 27; i++) {
    const name = `Run ${String(i).padStart(2, '0')}`
    const form = await post<Entity>(request, '/forms', { formTypeId: type.id, name })
    cleanup.track('/forms', form.id)
    if (i <= 2)
      await request.patch(`${API}${publicApi(`/forms/by-token/${form.shareToken}/submit`)}`, {
        data: {},
      })
  }

  await page.goto('/forms')
  await search(page, title)
  await expect(range(page)).toHaveText('1 to 25 of 27')
  expect((await names(page, 2))[0]).toBe('Run 27')

  await page.getByLabel('Order').selectOption({ label: 'Name, A to Z' })
  await expect(page.locator('tbody tr').first()).toContainText('Run 01')
  await shoot(page, 'forms-paged')

  await page.getByRole('button', { name: 'Next' }).click()
  await expect(range(page)).toHaveText('26 to 27 of 27')
  expect(await names(page, 2)).toEqual(['Run 26', 'Run 27'])
  await expect(page.getByRole('button', { name: 'Next' })).toBeDisabled()

  await page.reload()
  await expect(range(page)).toHaveText('26 to 27 of 27')
  await expect(page.getByRole('searchbox')).toHaveValue(title)
  await page.goBack()
  await expect(range(page)).toHaveText('1 to 25 of 27')

  await page.getByLabel('Status').selectOption({ label: 'Submitted' })
  await expect(range(page)).toHaveText('1 to 2 of 2')

  // The sidebar counts the whole type, not this page, and keeps the other filters.
  const sidebar = page.getByRole('complementary').getByRole('button', { name: title })
  await expect(sidebar).toContainText('27')
  await sidebar.click()
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(title)
  await expect(range(page)).toHaveText('1 to 2 of 2')

  await page.getByLabel('Status').selectOption({ label: 'In progress' })
  await expect(page.getByText('Nothing matches these filters.')).toBeVisible()
  await shoot(page, 'forms-no-matches')
  await page.getByRole('button', { name: 'Clear filters' }).click()
  await expect(range(page)).toHaveText('1 to 25 of 27')
})

test('deleting the last row of the last page goes to the page before it', async ({
  page,
  request,
}) => {
  const title = uniqueName('Last page')
  const type = await post<Entity>(request, '/form-types', { title })
  cleanup.track('/form-types', type.id)
  for (let i = 0; i < 26; i++) {
    const form = await post<Entity>(request, '/forms', { formTypeId: type.id })
    cleanup.track('/forms', form.id)
  }

  await page.goto(`/forms?type=${type.id}&page=2`)
  await expect(range(page)).toHaveText('26 to 26 of 26')
  await page.getByRole('button', { name: 'Delete' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Delete' }).click()
  await expect(range(page)).toHaveText('1 to 25 of 25')
  await expect(page).not.toHaveURL(/page=/)
})

test('a visitor searches and pages the forms', async ({ browser, request }) => {
  const title = uniqueName('Visitor paging')
  const type = await post<Entity>(request, '/form-types', { title })
  cleanup.track('/form-types', type.id)
  for (let i = 0; i < 26; i++) {
    const form = await post<Entity>(request, '/forms', { formTypeId: type.id })
    cleanup.track('/forms', form.id)
  }
  const context = await browser.newContext({
    baseURL: BASE_URL,
    storageState: { cookies: [], origins: [] },
  })
  const page = await context.newPage()

  await page.goto(publicPage('/forms'))
  await search(page, title)
  await expect(range(page)).toHaveText('1 to 25 of 26')
  await shoot(page, 'visitor-forms-paged')
  await page.getByRole('button', { name: 'Next' }).click()
  await expect(range(page)).toHaveText('26 to 26 of 26')
  await context.close()
})

test('batteries are filtered by status and paged, for the owner and a visitor', async ({
  page,
  browser,
  request,
}) => {
  const title = uniqueName('Battery paging')
  const type = await post<Entity>(request, '/form-types', { title: uniqueName('Slot') })
  cleanup.track('/form-types', type.id)
  const batteryType = await post<Entity>(request, '/battery-types', {
    title,
    formTypeIds: [type.id, type.id],
  })
  cleanup.track('/battery-types', batteryType.id)
  for (let i = 1; i <= 26; i++) {
    const battery = await post<{ id: string; forms: { formId: string; shareToken: string }[] }>(
      request,
      '/batteries',
      { batteryTypeId: batteryType.id, name: `Cohort ${String(i).padStart(2, '0')}` },
    )
    cleanup.track('/batteries', battery.id)
    for (const slot of battery.forms) {
      cleanup.track('/forms', slot.formId)
      if (i === 1) {
        await request.patch(`${API}${publicApi(`/forms/by-token/${slot.shareToken}/submit`)}`, {
          data: {},
        })
      }
    }
  }

  await page.goto('/batteries')
  await search(page, title)
  await expect(range(page)).toHaveText('1 to 25 of 26')
  await shoot(page, 'batteries-paged')
  await page.getByRole('button', { name: 'Next' }).click()
  await expect(range(page)).toHaveText('26 to 26 of 26')
  await expect(page.locator('tbody tr')).toContainText('Cohort 01')
  await page.getByLabel('Status').selectOption({ label: 'Complete' })
  await expect(range(page)).toHaveText('1 to 1 of 1')
  await expect(page.locator('tbody tr')).toContainText('Complete')

  const context = await browser.newContext({
    baseURL: BASE_URL,
    storageState: { cookies: [], origins: [] },
  })
  const visitor = await context.newPage()
  await visitor.goto(publicPage('/batteries'))
  await search(visitor, title)
  await expect(range(visitor)).toHaveText('1 to 25 of 26')
  await visitor.getByLabel('Order').selectOption({ label: 'Name, A to Z' })
  await expect(visitor.locator('tbody tr').first()).toContainText('Cohort 01')
  await shoot(visitor, 'visitor-batteries-paged')
  await context.close()
})

test('the type lists page and search, and the pickers still hold every type', async ({
  page,
  request,
}) => {
  const title = uniqueName('Many')
  for (let i = 1; i <= 26; i++) {
    const name = `${title} ${String(i).padStart(2, '0')}`
    const type = await post<Entity>(request, '/form-types', { title: name })
    cleanup.track('/form-types', type.id)
    const battery = await post<Entity>(request, '/battery-types', { title: name, formTypeIds: [] })
    cleanup.track('/battery-types', battery.id)
  }

  for (const path of ['form-types', 'battery-types']) {
    await page.goto(`/${path}`)
    await search(page, title)
    await expect(range(page)).toHaveText('1 to 25 of 26')
    await page.getByLabel('Order').selectOption({ label: 'Title, A to Z' })
    await expect(page.locator('tbody tr').first()).toContainText(`${title} 01`)
    await shoot(page, `${path}-paged`)
    await page.getByRole('button', { name: 'Next' }).click()
    await expect(range(page)).toHaveText('26 to 26 of 26')
    await expect(page.locator('tbody tr')).toContainText(`${title} 26`)
  }

  // The oldest one would be on the second page of the lists.
  const first = { label: `${title} 01` }
  await page.goto('/forms/new')
  await page.getByLabel('Form Type').selectOption(first)
  await page.goto('/batteries/new')
  await page.getByLabel('Battery Type').selectOption(first)
})
