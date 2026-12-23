import { test, expect, request as apiRequest } from '@playwright/test'
import {
  API,
  Cleanup,
  E2E_OWNER,
  post,
  publicApi,
  shoot,
  trackConsoleErrors,
  uniqueName,
  type Entity,
} from './helpers'

// The change history (issue #26): an edit in the builder appears on /history with its user.
// Issue #31: so do a visitor's writes and a respondent's steps, without their answers.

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

test("a visitor rename and a respondent's steps show on the change history", async ({
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const type = await post<Entity>(request, '/form-types', {
    title: uniqueName('E2E History visitor'),
    formJson: { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'q1', title: 'Q' }] }] },
  })
  cleanup.track('/form-types', type.id)

  // A browser without a session, as on the public page.
  const visitor = await apiRequest.newContext()
  const name = uniqueName('E2E History visitor form')
  const created = await visitor.post(`${API}${publicApi('/forms')}`, {
    data: { formTypeId: type.id, name: 'First name' },
  })
  expect(created.status()).toBe(201)
  const form = (await created.json()) as { id: string; shareToken: string }
  cleanup.track('/forms', form.id)
  const byToken = `${API}${publicApi(`/forms/by-token/${form.shareToken}`)}`
  expect((await visitor.patch(byToken, { data: { name } })).status()).toBe(200)
  const at = new Date().toISOString()
  const events = [
    { seq: 0, command: 'StartForm', at, payload: { data: {}, pageNo: 0 } },
    { seq: 1, command: 'ChangeAnswer', at, payload: { name: 'q1', value: 'secret answer' } },
    { seq: 2, command: 'ChangeAnswer', at, payload: { name: 'q1', value: 'secret answer 2' } },
  ]
  expect((await visitor.post(`${byToken}/commands`, { data: { commands: events } })).status()).toBe(
    204,
  )
  await visitor.dispose()

  await page.goto(`/history?search=${encodeURIComponent(name)}`)
  await expect(page.getByTestId('history-entry')).toHaveCount(0)
  await page.getByRole('combobox', { name: 'Who' }).selectOption('visitor')
  await expect(page).toHaveURL(/kind=visitor/)
  const rename = page.getByTestId('history-entry').first()
  await expect(rename).toContainText(`Renamed form ${name}`)
  await expect(rename.getByTestId('history-change')).toHaveText(`First name → ${name}`)
  await expect(rename.getByTestId('history-user')).toHaveText(/^\s*by visitor [0-9a-f]{8}\s*$/)
  await expect(page.getByRole('combobox', { name: 'User' })).toHaveCount(0)
  await shoot(page, 'history-visitors')

  await page.getByRole('combobox', { name: 'Who' }).selectOption('respondent')
  const batch = page.getByTestId('history-batch')
  await expect(batch).toHaveCount(1)
  await expect(batch).toContainText(`3 steps on ${name}`)
  await expect(batch.getByTestId('history-counts')).toHaveText('started, answer changed \u00d72')
  await expect(page.getByText('secret answer')).toHaveCount(0)
  await shoot(page, 'history-respondents')
  await batch.getByRole('link', { name: 'Replay' }).click()
  await expect(page).toHaveURL(`/forms/${form.id}/replay`)
  expect(errors).toEqual([])
})
