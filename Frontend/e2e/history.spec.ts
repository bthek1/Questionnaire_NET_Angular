import { test, expect } from '@playwright/test'
import {
  Cleanup,
  E2E_OWNER,
  post,
  shoot,
  trackConsoleErrors,
  uniqueName,
  type Entity,
} from './helpers'

// The change history (issue #26): an edit in the builder appears on /history with its user.

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

test('a rename in the builder shows on the change history with who made it', async ({
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const before = uniqueName('E2E History')
  const type = await post<Entity>(request, '/form-types', {
    title: before,
    formJson: { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'q1', title: 'Q' }] }] },
  })
  cleanup.track('/form-types', type.id)
  const after = uniqueName('E2E History renamed')

  await page.goto(`/form-types/${type.id}/json`)
  await page.getByRole('button', { name: 'Rename' }).click()
  await expect(page.getByRole('button', { name: 'Cancel' })).toBeVisible()
  await page.getByRole('textbox').first().fill(after)
  await page.getByRole('button', { name: 'Save', exact: true }).first().click()
  await expect(page.getByRole('heading', { name: after })).toBeVisible()

  // The builder's own link, not the sidebar's: the history of this type only.
  await page.locator(`a[href="/history?entity=form_type&entityId=${type.id}"]`).click()
  await expect(page.getByRole('heading', { name: 'Change history' })).toBeVisible()
  await expect(page.getByTestId('history-one-row')).toBeVisible()
  await expect(page.getByTestId('history-entry')).toHaveCount(2)
  await expect(page.getByTestId('history-entry').last()).toContainText('Created form type')
  await page.getByRole('button', { name: 'Show all' }).click()
  await expect(page.getByTestId('history-one-row')).toBeHidden()

  await page.getByRole('searchbox').fill(after)
  await expect(page).toHaveURL(/search=/)
  const rows = page.getByTestId('history-entry')
  await expect(rows).toHaveCount(1)
  const row = rows.first()
  await expect(row).toContainText('Changed form type')
  await expect(row.getByTestId('history-user')).toHaveText(`by ${E2E_OWNER.email}`)
  await expect(row.getByTestId('history-change')).toHaveText(`${before} → ${after}`)
  await row.getByRole('link', { name: after }).click()
  await expect(page).toHaveURL(`/form-types/${type.id}/json`)

  await page.goBack()
  await expect(rows).toHaveCount(1)
  await page.getByRole('combobox', { name: 'Kind' }).selectOption('form_type')
  await expect(page).toHaveURL(/entity=form_type/)
  await expect(rows).toHaveCount(1)

  await page.goto('/history')
  await expect(rows.first()).toBeVisible()
  await shoot(page, 'history')
  expect(errors).toEqual([])
})
