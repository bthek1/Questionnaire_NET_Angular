import { test, expect } from '@playwright/test'
import { API, Cleanup, get, post, shoot, trackConsoleErrors, typeAnswer, uniqueName, type Entity } from './helpers'

// Respondent and owner flows against the real backend behind /api.
// Data is seeded through the API; the UI under test is only the respondent and results pages.

const surveyJson = {
  calculatedValues: [{ name: 'mood_score', expression: '{q2}', title: 'Mood score' }],
  pages: [
    {
      name: 'p1',
      elements: [
        { type: 'text', name: 'q1', title: 'Your name', isRequired: true },
        {
          type: 'radiogroup',
          name: 'q2',
          title: 'Mood',
          choices: [
            { value: '1', text: 'Good' },
            { value: '2', text: 'Bad' },
          ],
        },
      ],
    },
  ],
}

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

test('respondent completes a questionnaire and the owner sees results', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const title = uniqueName('E2E Survey')
  const type = await post<Entity>(request, '/questionnaire-types/', { title, questionnaireJson: surveyJson })
  cleanup.track('/questionnaire-types/', type.id)
  const instance = await post<Entity>(request, '/questionnaires/', { questionnaireTypeId: type.id, name: 'E2E run' })
  cleanup.track('/questionnaires/', instance.id)

  await page.goto(`/take/${instance.shareToken}`)
  await expect(page.getByText('Your name')).toBeVisible()
  await shoot(page, 'take-questionnaire')
  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByText('Good', { exact: true }).click()
  await expect(page.getByRole('radio', { name: 'Good' })).toBeChecked()
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()
  await shoot(page, 'take-questionnaire-done')

  const saved = await get<{ submittedAt: string | null; answers: Record<string, unknown>; surveyJsonSnapshot: object }>(
    request,
    `/questionnaires/${instance.id}/`,
  )
  expect(saved.submittedAt).not.toBeNull()
  expect(saved.answers).toMatchObject({ q1: 'Ada', q2: '1' })
  expect(saved.surveyJsonSnapshot).toEqual(surveyJson)

  await page.goto(`/take/${instance.shareToken}`)
  await expect(page.getByRole('heading', { name: 'Already submitted' })).toBeVisible()

  await page.goto(`/questionnaires/${instance.id}/results`)
  await expect(page.getByRole('button', { name: 'Download PDF' })).toBeVisible()
  await expect(page.getByText('Mood score')).toBeVisible()
  await expect(page.getByText('1', { exact: true })).toBeVisible()
  await shoot(page, 'results')

  const pdf = await request.get(`${API}/questionnaires/${instance.id}/pdf/`)
  expect(pdf.headers()['content-type']).toBe('application/pdf')

  expect(errors).toEqual([])
})

test('take page shows not found for an unknown token', async ({ page }) => {
  await page.goto('/take/does-not-exist')
  await expect(page.getByText(/not found/i).first()).toBeVisible()
})

test('respondent completes a battery and the owner sees it complete', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const one = { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'a', title: 'First survey question' }] }] }
  const two = { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'b', title: 'Second survey question' }] }] }
  const typeA = await post<Entity>(request, '/questionnaire-types/', { title: uniqueName('E2E A'), questionnaireJson: one })
  cleanup.track('/questionnaire-types/', typeA.id)
  const typeB = await post<Entity>(request, '/questionnaire-types/', { title: uniqueName('E2E B'), questionnaireJson: two })
  cleanup.track('/questionnaire-types/', typeB.id)
  const batteryType = await post<Entity>(request, '/battery-types/', {
    title: uniqueName('E2E Battery'),
    questionnaireTypeIds: [typeA.id, typeB.id],
  })
  cleanup.track('/battery-types/', batteryType.id)
  const batteryName = uniqueName('E2E battery run')
  const battery = await post<Entity & { questionnaires: unknown[] }>(request, '/batteries/', {
    battery_type: batteryType.id,
    name: batteryName,
  })
  cleanup.track('/batteries/', battery.id)
  expect(battery.questionnaires).toHaveLength(2)

  await page.goto(`/take-battery/${battery.shareToken}`)
  await expect(page.getByText('Survey 1 of 2')).toBeVisible()
  await shoot(page, 'take-battery')
  await typeAnswer(page, 'First survey question', 'one')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByText('Survey 2 of 2')).toBeVisible()
  await typeAnswer(page, 'Second survey question', 'two')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page).toHaveURL(new RegExp(`/take-battery/${battery.shareToken}$`))
  await expect(page.getByRole('heading', { name: 'All done!' })).toBeVisible()
  await shoot(page, 'take-battery-done')

  const saved = await get<{ isComplete: boolean }>(request, `/batteries/${battery.id}/`)
  expect(saved.isComplete).toBe(true)

  await page.goto(`/batteries/${battery.id}`)
  await expect(page.getByRole('heading', { name: batteryName })).toBeVisible()
  await expect(page.getByText('Submitted').first()).toBeVisible()
  await shoot(page, 'battery-detail')

  expect(errors).toEqual([])
})

test('list pages render backend data', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const title = uniqueName('E2E List Survey')
  const type = await post<Entity>(request, '/questionnaire-types/', { title, questionnaireJson: surveyJson })
  cleanup.track('/questionnaire-types/', type.id)
  const runName = uniqueName('E2E list run')
  const instance = await post<Entity>(request, '/questionnaires/', { questionnaireTypeId: type.id, name: runName })
  cleanup.track('/questionnaires/', instance.id)
  const btTitle = uniqueName('E2E List Battery')
  const bt = await post<Entity>(request, '/battery-types/', { title: btTitle, questionnaireTypeIds: [type.id] })
  cleanup.track('/battery-types/', bt.id)
  const bName = uniqueName('E2E list battery run')
  const b = await post<Entity>(request, '/batteries/', { battery_type: bt.id, name: bName })
  cleanup.track('/batteries/', b.id)

  for (const [name, path, text] of [
    ['questionnaire-types', '/questionnaire-types', title],
    ['questionnaires', '/questionnaires', runName],
    ['battery-types', '/battery-types', btTitle],
    ['batteries', '/batteries', bName],
    ['share-links', '/questionnaire-types/share', title],
  ] as const) {
    await page.goto(path)
    await expect(page.getByText(text).first(), path).toBeVisible()
    await shoot(page, `list-${name}`)
  }
  expect(errors).toEqual([])
})
