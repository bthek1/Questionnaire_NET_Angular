import { test, expect } from '@playwright/test'
import { Cleanup, get, idFromUrl, post, shoot, trackConsoleErrors, uniqueName, type Entity } from './helpers'

// Owner flows driven through the UI: build, deploy, share, battery setup, redirects.

type TypeDetail = { title: string; questionnaireJson: Record<string, unknown> }

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

test('create a questionnaire type from a template and open the builder', async ({ page }) => {
  const errors = trackConsoleErrors(page)
  const title = uniqueName('E2E Created')
  await page.goto('/questionnaire-types/new')
  await expect(page.getByRole('heading', { name: 'New Questionnaire' })).toBeVisible()
  await shoot(page, 'type-new')
  await page.getByRole('button', { name: 'Create & Open Editor' }).click()
  await expect(page.getByText('Title is required')).toBeVisible()

  await page.getByLabel('Title').fill(title)
  await page.getByRole('button', { name: /Customer Satisfaction/ }).click()
  await page.getByRole('button', { name: 'Create & Open Editor' }).click()
  await expect(page).toHaveURL(/\/questionnaire-types\/[^/]+\/json$/)
  cleanup.track('/questionnaire-types/', idFromUrl(page, /questionnaire-types\/([^/]+)\/json/))

  await expect(page.getByRole('heading', { name: title })).toBeVisible()
  await expect(page.getByTestId('survey-preview').getByText('How likely are you to recommend us?')).toBeVisible()
  expect(errors).toEqual([])
})

test('visual editor edits save and keep unknown properties', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const json = {
    customTopLevel: { keep: [1, 2, 3] },
    pages: [
      {
        name: 'p1',
        elements: [{ type: 'text', name: 'q1', title: 'Original question', customProp: 'stay' }],
      },
    ],
  }
  const type = await post<Entity>(request, '/questionnaire-types/', { title: uniqueName('E2E Visual'), questionnaireJson: json })
  cleanup.track('/questionnaire-types/', type.id)

  await page.goto(`/questionnaire-types/${type.id}/json`)
  await expect(page.getByTestId('unknown-props-badge')).toBeVisible()
  await expect(page.getByTestId('survey-preview').getByText('Original question')).toBeVisible()

  await page.getByTestId('survey-title-input').fill('Visual title')
  await page.getByTestId('add-question-btn-0').click()
  await page.getByTestId('element-expand-btn-1').click()
  await page.getByTestId('element-title-input-1').fill('Added question')
  await page.getByTestId('element-required-checkbox-1').check()
  await expect(page.getByTestId('survey-preview').getByText('Added question')).toBeVisible()
  await shoot(page, 'builder-visual')

  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(page.getByText('Saved successfully.')).toBeVisible()

  const saved = await get<TypeDetail>(request, `/questionnaire-types/${type.id}/`)
  expect(saved.questionnaireJson).toEqual({
    customTopLevel: { keep: [1, 2, 3] },
    title: 'Visual title',
    pages: [
      {
        name: 'p1',
        elements: [
          { type: 'text', name: 'q1', title: 'Original question', customProp: 'stay' },
          { type: 'text', name: 'question2', title: 'Added question', isRequired: true },
        ],
      },
    ],
  })

  await page.reload()
  await expect(page.getByTestId('survey-preview').getByText('Added question')).toBeVisible()
  expect(errors).toEqual([])
})

test('JSON mode validates, previews and saves', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const type = await post<Entity>(request, '/questionnaire-types/', {
    title: uniqueName('E2E Json'),
    questionnaireJson: { pages: [{ name: 'p1', elements: [] }] },
  })
  cleanup.track('/questionnaire-types/', type.id)

  await page.goto(`/questionnaire-types/${type.id}/json`)
  await page.getByRole('button', { name: 'JSON', exact: true }).click()
  const box = page.getByTestId('json-textarea')
  await box.fill('{ not json')
  await expect(page.getByText('Invalid JSON')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()

  const next = { pages: [{ name: 'p1', elements: [{ type: 'comment', name: 'c1', title: 'Typed in JSON' }] }] }
  await box.fill(JSON.stringify(next, null, 2))
  await expect(page.getByText('Invalid JSON')).toBeHidden()
  await expect(page.getByTestId('survey-preview').getByText('Typed in JSON')).toBeVisible()
  await shoot(page, 'builder-json')
  await page.keyboard.press('Control+s')
  await expect(page.getByText('Saved successfully.')).toBeVisible()
  expect((await get<TypeDetail>(request, `/questionnaire-types/${type.id}/`)).questionnaireJson).toEqual(next)

  await page.getByRole('button', { name: 'Visual', exact: true }).click()
  await expect(page.getByTestId('element-expand-btn-0')).toHaveText(/Typed in JSON/)
  expect(errors).toEqual([])
})

test('builder rename and preview theme persist', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const type = await post<Entity>(request, '/questionnaire-types/', {
    title: uniqueName('E2E Rename'),
    questionnaireJson: { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'q1', title: 'Q' }] }] },
  })
  cleanup.track('/questionnaire-types/', type.id)
  const renamed = uniqueName('E2E Renamed')

  await page.goto(`/questionnaire-types/${type.id}/json`)
  await page.getByRole('button', { name: 'Rename' }).click()
  // Angular renders on the next tick, so wait for the rename form before picking the first textbox.
  await expect(page.getByRole('button', { name: 'Cancel' })).toBeVisible()
  await page.getByRole('textbox').first().fill(renamed)
  await page.getByRole('button', { name: 'Save', exact: true }).first().click()
  await expect(page.getByRole('heading', { name: renamed })).toBeVisible()
  expect((await get<TypeDetail>(request, `/questionnaire-types/${type.id}/`)).title).toBe(renamed)

  await page.getByTestId('preview-theme-select').selectOption('Sharp')
  await page.reload()
  await expect(page.getByTestId('preview-theme-select')).toHaveValue('Sharp')
  await page.getByTestId('preview-theme-select').selectOption('Default')
  expect(errors).toEqual([])
})

test('deploy a questionnaire and copy its share link', async ({ page, context, request }) => {
  const errors = trackConsoleErrors(page)
  await context.grantPermissions(['clipboard-read', 'clipboard-write'])
  const title = uniqueName('E2E Deploy')
  const type = await post<Entity>(request, '/questionnaire-types/', {
    title,
    questionnaireJson: { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'q1', title: 'Q' }] }] },
  })
  cleanup.track('/questionnaire-types/', type.id)
  const runName = uniqueName('E2E deployed run')

  await page.goto('/questionnaires/new')
  await expect(page.getByRole('heading', { name: 'New Deployment' })).toBeVisible()
  await page.getByLabel('Questionnaire Type').selectOption({ label: title })
  await page.getByLabel('Name (optional)').fill(runName)
  await shoot(page, 'questionnaire-new')
  await page.getByRole('button', { name: 'Create', exact: true }).click()
  await expect(page).toHaveURL(/\/questionnaires$/)

  const row = page.getByRole('row').filter({ hasText: runName })
  await expect(row.getByText('Pending', { exact: true })).toBeVisible()
  const list = await get<(Entity & { name: string })[]>(request, '/questionnaires/')
  const created = list.find((q) => q.name === runName)
  expect(created).toBeDefined()
  cleanup.track('/questionnaires/', created!.id)

  await row.getByRole('button', { name: 'Copy Link' }).click()
  await expect(row.getByRole('button', { name: 'Copied!' })).toBeVisible()
  expect(await page.evaluate(() => navigator.clipboard.readText())).toMatch(
    new RegExp(`/take/${created!.shareToken}$`),
  )

  await page.goto('/questionnaire-types/share')
  const shareRow = page.getByRole('row').filter({ hasText: title })
  await shareRow.getByRole('button', { name: 'Copy' }).click()
  await expect(shareRow.getByRole('button', { name: 'Copied!' })).toBeVisible()
  expect(errors).toEqual([])
})

test('build a battery type, reorder it and deploy a battery', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const titles = [uniqueName('E2E Slot A'), uniqueName('E2E Slot B'), uniqueName('E2E Slot C')]
  const types: Entity[] = []
  for (const title of titles) {
    const t = await post<Entity>(request, '/questionnaire-types/', {
      title,
      questionnaireJson: { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'q1', title }] }] },
    })
    cleanup.track('/questionnaire-types/', t.id)
    types.push(t)
  }
  const btTitle = uniqueName('E2E Built Battery')

  await page.goto('/battery-types/new')
  await expect(page.getByRole('heading', { name: 'New Battery Type' })).toBeVisible()
  await page.getByLabel('Title').fill(btTitle)
  await page.getByRole('button', { name: 'Create & Add Surveys' }).click()
  await expect(page.getByRole('heading', { name: 'Edit Battery Type' })).toBeVisible()
  const btId = idFromUrl(page, /battery-types\/([^/]+)$/)
  cleanup.track('/battery-types/', btId)
  await expect(page.getByText('No surveys added yet.')).toBeVisible()

  const add = page.locator('#add-type-select')
  for (const title of titles) await add.selectOption({ label: title })
  const rows = page.locator('form .space-y-1 > div')
  await expect(rows).toHaveCount(3)

  // [A, B, C] -> move C up -> [A, C, B] -> remove A -> [C, B]
  await rows.nth(2).getByRole('button', { name: '↑' }).click()
  await rows.nth(0).getByRole('button', { name: 'Remove' }).click()
  await expect(rows).toHaveCount(2)
  await expect(rows.nth(0)).toContainText(titles[2])
  await expect(rows.nth(1)).toContainText(titles[1])
  await shoot(page, 'battery-type-edit')
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(page).toHaveURL(/\/battery-types$/)

  const bt = await get<{ questionnaireTypeIds: string[] }>(request, `/battery-types/${btId}/`)
  expect(bt.questionnaireTypeIds).toEqual([types[2].id, types[1].id])

  const runName = uniqueName('E2E deployed battery')
  await page.goto(`/batteries/new?batteryTypeId=${btId}`)
  await expect(page.getByRole('heading', { name: 'Deploy Battery' })).toBeVisible()
  await expect(page.getByLabel('Battery Type')).toHaveValue(btId)
  await page.getByLabel('Name (optional)').fill(runName)
  await shoot(page, 'battery-new')
  await page.getByRole('button', { name: /^Deploy/ }).click()
  await expect(page).toHaveURL(/\/batteries\/[^/]+$/)
  cleanup.track('/batteries/', idFromUrl(page, /batteries\/([^/]+)$/))
  await expect(page.getByRole('heading', { name: runName })).toBeVisible()
  await expect(page.getByRole('row').filter({ hasText: titles[2] })).toContainText('Pending')
  await expect(page.getByRole('row').filter({ hasText: titles[1] })).toContainText('Pending')
  expect(errors).toEqual([])
})

test('id routes redirect to their default child page', async ({ page, request }) => {
  const type = await post<Entity>(request, '/questionnaire-types/', {
    title: uniqueName('E2E Redirect'),
    questionnaireJson: { pages: [{ name: 'p1', elements: [] }] },
  })
  cleanup.track('/questionnaire-types/', type.id)
  const instance = await post<Entity>(request, '/questionnaires/', { questionnaireTypeId: type.id, name: 'r' })
  cleanup.track('/questionnaires/', instance.id)

  await page.goto(`/questionnaires/${instance.id}`)
  await expect(page).toHaveURL(new RegExp(`/questionnaires/${instance.id}/results$`))
  await page.goto(`/questionnaires/${instance.id}/some-response`)
  await expect(page).toHaveURL(new RegExp(`/questionnaires/${instance.id}/results$`))
})
