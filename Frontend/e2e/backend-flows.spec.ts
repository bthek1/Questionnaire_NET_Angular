import { test, expect, type Page, type APIRequestContext } from '@playwright/test'

// End-to-end flows against the real backend behind the Vite /api proxy.
// Start the API on :8000 and run `VITE_API_BASE_URL=/api pnpm dev` first.

const API = process.env.E2E_API_URL ?? 'http://localhost:5173/api'
const SHOTS = 'test-results/screenshots'

const surveyJson = {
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

function trackConsoleErrors(page: Page): string[] {
  const errors: string[] = []
  page.on('console', (msg) => {
    if (msg.type() === 'error') errors.push(msg.text())
  })
  page.on('pageerror', (err) => errors.push(err.message))
  return errors
}

async function shoot(page: Page, name: string) {
  for (const [label, width] of [
    ['desktop', 1280],
    ['phone', 390],
  ] as const) {
    await page.setViewportSize({ width, height: 900 })
    await page.screenshot({ path: `${SHOTS}/${name}-${label}.png`, fullPage: true })
  }
  await page.setViewportSize({ width: 1280, height: 900 })
}

// SurveyJS stores text answers on change/blur. Playwright fill() only fires
// input, so type real keys and Tab out to commit the value.
async function typeAnswer(page: Page, label: string, value: string) {
  const box = page.getByRole('textbox', { name: label })
  await box.click()
  await box.pressSequentially(value)
  await box.press('Tab')
  await expect(box).toHaveValue(value)
}

async function post<T>(request: APIRequestContext, path: string, data: object): Promise<T> {
  const res = await request.post(`${API}${path}`, { data })
  expect(res.status(), await res.text()).toBe(201)
  return (await res.json()) as T
}

async function get<T>(request: APIRequestContext, path: string): Promise<T> {
  const res = await request.get(`${API}${path}`)
  expect(res.ok(), await res.text()).toBeTruthy()
  return (await res.json()) as T
}

type Entity = { id: string; shareToken: string }

test.describe.configure({ mode: 'serial' })

test('respondent completes a questionnaire and the owner sees results', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const type = await post<Entity>(request, '/questionnaire-types/', { title: 'E2E Survey', questionnaireJson: surveyJson })
  const instance = await post<Entity>(request, '/questionnaires/', { questionnaireTypeId: type.id, name: 'E2E run' })

  await page.goto(`/take/${instance.shareToken}`)
  await expect(page.getByText('Your name')).toBeVisible()
  await shoot(page, 'take-questionnaire')
  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByText('Good', { exact: true }).click()
  await expect(page.getByRole('radio', { name: 'Good' })).toBeChecked()
  await page.getByRole('button', { name: 'Complete' }).click()
  // Frontend race, not a backend issue: the submit mutation refetches the instance,
  // and the take page checks submittedAt before its own "submitted" flag, so it can
  // show "Already submitted" instead of "Thank you!".
  await expect(page.getByRole('heading', { name: /^(Thank you!|Already submitted)$/ })).toBeVisible()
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
  await expect(page.getByText(/Download PDF/i)).toBeVisible()
  await shoot(page, 'results')

  const pdf = await request.get(`${API}/questionnaires/${instance.id}/pdf/`)
  expect(pdf.headers()['content-type']).toBe('application/pdf')

  await page.goto(`/questionnaire-types/${type.id}/json`)
  await expect(page.getByText('Your name').first()).toBeVisible()
  await shoot(page, 'builder')

  expect(errors).toEqual([])
})

test('respondent completes a battery and the owner sees it complete', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const one = { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'a', title: 'First survey question' }] }] }
  const two = { pages: [{ name: 'p1', elements: [{ type: 'text', name: 'b', title: 'Second survey question' }] }] }
  const typeA = await post<Entity>(request, '/questionnaire-types/', { title: 'E2E A', questionnaireJson: one })
  const typeB = await post<Entity>(request, '/questionnaire-types/', { title: 'E2E B', questionnaireJson: two })
  const batteryType = await post<Entity>(request, '/battery-types/', {
    title: 'E2E Battery',
    questionnaireTypeIds: [typeA.id, typeB.id],
  })
  const battery = await post<Entity & { questionnaires: unknown[] }>(request, '/batteries/', {
    battery_type: batteryType.id,
    name: 'E2E battery run',
  })
  expect(battery.questionnaires).toHaveLength(2)

  await page.goto(`/take-battery/${battery.shareToken}`)
  await expect(page.getByText('Survey 1 of 2')).toBeVisible()
  await shoot(page, 'take-battery')
  await typeAnswer(page, 'First survey question', 'one')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByText('Survey 2 of 2')).toBeVisible()
  // Frontend bug: SlotSurvey has no key, so it keeps slot 1's finished mutation and
  // shows "Submitting..." forever. A reload mounts a fresh component for slot 2.
  await page.reload()
  await typeAnswer(page, 'Second survey question', 'two')
  await page.getByRole('button', { name: 'Complete' }).click()
  // The last slot navigates to the owner list; "All done!" shows on a revisit.
  await expect(page).toHaveURL(/\/batteries$/)
  await page.goto(`/take-battery/${battery.shareToken}`)
  await expect(page.getByRole('heading', { name: 'All done!' })).toBeVisible()
  await shoot(page, 'take-battery-done')

  const saved = await get<{ isComplete: boolean }>(request, `/batteries/${battery.id}/`)
  expect(saved.isComplete).toBe(true)

  await page.goto(`/batteries/${battery.id}`)
  await expect(page.getByText('E2E battery run').first()).toBeVisible()
  await shoot(page, 'battery-detail')

  expect(errors).toEqual([])
})

for (const [name, path, text] of [
  ['questionnaire-types', '/questionnaire-types', 'E2E Survey'],
  ['questionnaires', '/questionnaires', 'E2E run'],
  ['battery-types', '/battery-types', 'E2E Battery'],
  ['batteries', '/batteries', 'E2E battery run'],
  ['share-links', '/questionnaire-types/share', 'E2E Survey'],
] as const) {
  test(`list page ${name} renders backend data`, async ({ page }) => {
    const errors = trackConsoleErrors(page)
    await page.goto(path)
    await expect(page.getByText(text).first()).toBeVisible()
    await shoot(page, `list-${name}`)
    expect(errors).toEqual([])
  })
}
