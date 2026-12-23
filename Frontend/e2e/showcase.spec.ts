import { test, expect, type Page } from '@playwright/test'
import { fold, type RespondentCommand } from '../forms/src/app/lib/respondent-commands'
import {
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

// The Feature Showcase template from creation to metric cards, with every page on screen.

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

async function next(page: Page, title: string) {
  await page.getByRole('button', { name: 'Next' }).click()
  await expect(page.getByText(title, { exact: true })).toBeVisible()
  await shoot(page, `showcase-${title.toLowerCase().replace(/\W+/g, '-')}`)
}

const question = (page: Page, name: string) => page.locator(`[data-name="${name}"]`)

test('the showcase template is created, answered and scored', async ({ page, request }) => {
  test.setTimeout(180_000)
  const errors = trackConsoleErrors(page)

  await page.goto('/form-types/new')
  await fill(page.getByLabel('Title'), uniqueName('E2E Showcase'))
  await page.getByRole('button', { name: /Feature Showcase/ }).click()
  await shoot(page, 'showcase-template')
  await page.getByRole('button', { name: 'Create & Open Editor' }).click()
  await expect(page).toHaveURL(/\/form-types\/[^/]+\/json$/)
  const typeId = idFromUrl(page, /form-types\/([^/]+)\/json/)
  cleanup.track('/form-types', typeId)
  await expect(
    page.getByTestId('survey-preview').getByText('Plain text (type: text)'),
  ).toBeVisible()
  await shoot(page, 'showcase-builder')

  const form = await post<Entity>(request, '/forms', { formTypeId: typeId })
  cleanup.track('/forms', form.id)
  await page.goto(publicPage(`/take/${form.shareToken}`))
  await expect(page.getByText('Text & Number Inputs', { exact: true })).toBeVisible()
  await shoot(page, 'showcase-text-number-inputs')

  await next(page, 'Masks & Validation')
  await question(page, 'valid_postcode').getByRole('textbox').fill('12')
  await page.getByRole('button', { name: 'Next' }).click()
  await expect(page.getByText('Enter exactly 4 digits.')).toBeVisible()
  await shoot(page, 'showcase-validation-error')
  await question(page, 'valid_postcode').getByRole('textbox').fill('3000')

  await next(page, 'Long Text & Multi-Text')
  await typeAnswer(page, 'First name', 'Ada')
  await next(page, 'Single-Choice Questions')
  await next(page, 'Multi-Choice Questions')
  await next(page, 'Rating & Scale Questions')
  await next(page, 'Matrix / Grid Questions')
  // The delete column is sticky: it covers the calculated column when the matrix is too wide.
  // Polled, because the matrix returns from its phone layout a moment after the resize.
  const budget = question(page, 'matrix_budget')
  await expect
    .poll(async () => {
      const cost = await budget.getByText('A$360').first().boundingBox()
      const remove = await budget.getByRole('button', { name: 'Remove' }).boundingBox()
      return !!cost && !!remove && cost.x + cost.width <= remove.x
    })
    .toBe(true)
  await next(page, 'Panels (Grouping & Repeating)')
  await next(page, 'Conditional Logic')
  await expect(question(page, 'cigarettes_per_day')).toHaveCount(0)
  await question(page, 'smoke_status').getByText('Yes', { exact: true }).click()
  await question(page, 'cigarettes_per_day').getByRole('spinbutton').fill('5')

  await next(page, 'Advanced Logic')
  await expect(page.getByText('Hello Ada.')).toBeVisible()
  await question(page, 'plan').getByText('Standard', { exact: true }).click()
  await expect(question(page, 'plan_sessions').getByRole('spinbutton')).toHaveValue('4')

  await next(page, 'Bonus Quiz')
  await question(page, 'quiz_heart').getByText('4', { exact: true }).click()
  await question(page, 'quiz_organs').getByText('Liver', { exact: true }).click()
  await question(page, 'quiz_organs').getByText('Kidney', { exact: true }).click()

  await next(page, 'Metrics & Scores')
  await question(page, 'height_cm').getByRole('spinbutton').fill('180')
  await question(page, 'weight_kg').getByRole('spinbutton').fill('100')
  await question(page, 'weight_kg').getByRole('spinbutton').press('Tab')
  await expect(page.getByText('30.9 (Above usual range)')).toBeVisible()
  await shoot(page, 'showcase-metrics-answered')

  await next(page, 'Display & Calculated Elements')
  await next(page, 'File & Signature')
  // A drawn signature is stored as an image, and the event log refuses a payload over 64 KB.
  const canvas = question(page, 'signature').locator('canvas')
  await canvas.scrollIntoViewIfNeeded()
  const pad = (await canvas.boundingBox())!
  await page.mouse.move(pad.x + 20, pad.y + 40)
  await page.mouse.down()
  for (let i = 1; i <= 40; i++)
    await page.mouse.move(pad.x + 20 + i * 8, pad.y + 60 + 35 * Math.sin(i))
  await page.mouse.up()
  await shoot(page, 'showcase-signed')

  await next(page, 'Summary')
  await expect(page.getByText('Moderate (2 points)')).toBeVisible()
  // SurveyJS shows its thank-you text before the app has stored the answers.
  const submitted = page.waitForResponse(
    (r) => r.url().endsWith('/submit') && r.request().method() === 'PATCH',
  )
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByText(/thank you/i)).toBeVisible()
  expect((await submitted).ok()).toBe(true)

  const saved = await get<{ answers: Record<string, unknown> }>(request, `/forms/${form.id}`)
  const log = await get<RespondentCommand[]>(request, `/forms/${form.id}/commands`)
  expect(saved.answers['signature']).toMatch(/^data:image/)
  expect(fold(log).at(-1)!.data).toEqual(saved.answers)

  await page.goto(`/forms/${form.id}/results`)
  const card = (label: string) =>
    page.getByText(label, { exact: true }).locator('xpath=following-sibling::p')
  await expect(card('Body mass index')).toHaveText('30.9')
  await expect(card('Quiz result')).toHaveText('Pass')
  await expect(card('Risk level')).toHaveText('Moderate')
  await expect(card('Total cost (AUD)')).toHaveText('360')
  await shoot(page, 'showcase-results')
  expect(errors).toEqual([])
})
