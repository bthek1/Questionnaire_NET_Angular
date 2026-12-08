import { test, expect, type APIRequestContext, type Page } from '@playwright/test'
import {
  Cleanup,
  get,
  post,
  shoot,
  trackConsoleErrors,
  typeAnswer,
  uniqueName,
  type Entity,
} from './helpers'
import { fold, type FormEvent } from '../src/app/lib/form-events'

// The respondent's edit history: the side panel lists every answer, and a click on a row
// moves the survey back to that point.

const surveyJson = {
  pages: [
    {
      name: 'p1',
      elements: [
        { type: 'text', name: 'name', title: 'Your name' },
        {
          type: 'radiogroup',
          name: 'mood',
          title: 'Mood',
          choices: [
            { value: 'good', text: 'Good' },
            { value: 'bad', text: 'Bad' },
          ],
        },
      ],
    },
    { name: 'p2', elements: [{ type: 'comment', name: 'notes', title: 'Notes' }] },
  ],
}

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

async function seedForm(request: APIRequestContext) {
  const type = await post<Entity>(request, '/form-types', {
    title: uniqueName('E2E History'),
    formJson: surveyJson,
  })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', { formTypeId: type.id, name: 'History run' })
  cleanup.track('/forms', form.id)
  return form
}

const panel = (page: Page) => page.getByTestId('history-panel')
const rows = (page: Page) => panel(page).getByTestId('history-row')

test('the history panel lists edits and a click moves the survey back', async ({
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const form = await seedForm(request)

  await page.goto(`/take/${form.shareToken}`)
  await expect(page.getByText('Your name')).toBeVisible()
  await expect(panel(page)).toContainText('Your answers will appear here')
  await shoot(page, 'history-empty')

  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByText('Good', { exact: true }).click()
  await page.getByText('Bad', { exact: true }).click()
  // Newest first: bad, good, Ada, Start. The latest row is the current state.
  await expect(rows(page)).toHaveCount(4)
  await expect(rows(page).nth(2)).toContainText('Your name')
  await expect(rows(page).nth(2)).toContainText('Ada')
  await expect(rows(page).first()).toContainText('bad')
  await expect(rows(page).first()).toHaveAttribute('aria-current', 'step')
  await expect(rows(page).first()).toBeDisabled()

  await page.getByRole('button', { name: 'Next' }).click()
  await expect(page.getByRole('textbox', { name: 'Notes' })).toBeVisible()
  await expect(rows(page).first()).toContainText('Page 2')
  await shoot(page, 'history-rows')

  // Back to the state right after "Mood = good": page 1, mood good.
  await rows(page).nth(2).click()
  await expect(page.getByRole('textbox', { name: 'Your name' })).toHaveValue('Ada')
  await expect(page.getByRole('radio', { name: 'Good' })).toBeChecked()
  await expect(rows(page).first()).toContainText('Back to #2')
  await expect(rows(page).first()).toHaveAttribute('aria-current', 'step')
  await shoot(page, 'history-jumped')

  // On a phone the panel is a drawer behind a button.
  await page.setViewportSize({ width: 390, height: 900 })
  await expect(panel(page)).toBeHidden()
  await page.getByRole('button', { name: /History \(\d+\)/ }).click()
  await expect(panel(page)).toBeVisible()
  await page.screenshot({ path: 'test-results/screenshots/history-drawer-phone.png' })
  await page.getByRole('button', { name: 'Close' }).click()
  await expect(panel(page)).toBeHidden()
  await page.setViewportSize({ width: 1280, height: 900 })

  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()

  const saved = await get<{ answers: Record<string, unknown> }>(request, `/forms/${form.id}`)
  expect(saved.answers).toEqual({ name: 'Ada', mood: 'good' })
  expect(errors).toEqual([])
})

test('a reload restores answers, page and history from the stored log', async ({
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const form = await seedForm(request)

  await page.goto(`/take/${form.shareToken}`)
  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByText('Good', { exact: true }).click()
  await page.getByRole('button', { name: 'Next' }).click()
  await expect(page.getByRole('textbox', { name: 'Notes' })).toBeVisible()
  await expect(rows(page)).toHaveCount(4)

  // Page hide sends the queue with a keepalive fetch; a reload hides the page.
  // The unload records closed, and the reloaded page records opened.
  await page.reload()
  await expect(page.getByRole('textbox', { name: 'Notes' })).toBeVisible()
  await expect(rows(page)).toHaveCount(6)
  await expect(rows(page).nth(0)).toContainText('Opened again')
  await expect(rows(page).nth(1)).toContainText('Closed')
  await expect(rows(page).nth(4)).toContainText('Ada')
  await page.getByRole('button', { name: 'Previous' }).click()
  await expect(page.getByRole('textbox', { name: 'Your name' })).toHaveValue('Ada')
  await expect(page.getByRole('radio', { name: 'Good' })).toBeChecked()
  await shoot(page, 'history-resumed')

  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()

  const log = await get<{ seq: number; type: string }[]>(
    request,
    `/forms/by-token/${form.shareToken}/events`,
  )
  expect(log.map((e) => e.seq)).toEqual(log.map((_, i) => i))
  expect(log[0].type).toBe('started')
  expect(log.map((e) => e.type).filter((t) => t === 'closed' || t === 'opened')).toEqual([
    'closed',
    'opened',
  ])
  expect(log.at(-1)!.type).toBe('completed')
  const bytes = JSON.stringify(log).length
  test.info().annotations.push({
    type: 'event log size',
    description: `${log.length} events, ${bytes} bytes, ${Math.round(bytes / log.length)} bytes per event`,
  })
  console.log(`event log: ${log.length} events, ${bytes} bytes`)
  expect(errors).toEqual([])
})

test('the owner replays a response, and the replay ends in the submitted answers', async ({
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const form = await seedForm(request)

  await page.goto(`/take/${form.shareToken}`)
  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByText('Bad', { exact: true }).click()
  await page.getByText('Good', { exact: true }).click()
  // Newest first: good, bad, Ada, Start. Wait for all four, since a new row shifts the rest.
  await expect(rows(page)).toHaveCount(4)
  await rows(page).nth(1).click()
  await expect(page.getByRole('radio', { name: 'Bad' })).toBeChecked()
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByRole('textbox', { name: 'Notes' }).fill('Felt better')
  await page.getByRole('textbox', { name: 'Notes' }).press('Tab')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()

  const saved = await get<{ answers: Record<string, unknown> }>(request, `/forms/${form.id}`)
  const log = await get<FormEvent[]>(request, `/forms/${form.id}/events`)
  // The reliability check: the stored log folds to exactly what was submitted.
  expect(fold(log).at(-1)!.data).toEqual(saved.answers)
  expect(saved.answers).toEqual({ name: 'Ada', mood: 'bad', notes: 'Felt better' })

  await page.goto(`/forms/${form.id}/results`)
  await page.getByRole('link', { name: 'Replay' }).click()
  await expect(page).toHaveURL(new RegExp(`/forms/${form.id}/replay$`))
  await expect(page.getByRole('heading', { name: /^Replay:/ })).toBeVisible()
  await expect(page.getByTestId('replay-position')).toContainText(`#0 of ${log.length - 1}`)
  await shoot(page, 'replay-start')

  const playback = page.getByRole('group', { name: 'Playback' })
  await playback.getByRole('button', { name: 'Forward' }).click()
  await expect(page.getByRole('textbox', { name: 'Your name' })).toHaveValue('Ada')
  await expect(page.getByRole('textbox', { name: 'Your name' })).not.toBeEditable()

  await playback.getByRole('button', { name: 'End' }).click()
  await expect(page.getByTestId('replay-position')).toContainText(
    `#${log.length - 1} of ${log.length - 1}`,
  )
  await expect(page.getByText('Felt better')).toBeVisible()
  await shoot(page, 'replay-end')

  // The jump back: the row restores the state with mood = bad.
  await panel(page).getByTestId('history-row').filter({ hasText: 'Back to #2' }).click()
  await expect(page.getByText('Your name')).toBeVisible()
  await expect(page.getByRole('radio', { name: 'Bad' })).toBeChecked()

  await playback.getByRole('button', { name: 'Start' }).click()
  await playback.getByRole('button', { name: '16x' }).click()
  await playback.getByRole('button', { name: 'Play' }).click()
  await expect(playback.getByRole('button', { name: 'Play' })).toBeVisible({ timeout: 10_000 })
  await expect(page.getByTestId('replay-position')).toContainText(
    `#${log.length - 1} of ${log.length - 1}`,
  )
  expect(errors).toEqual([])
})

test('each battery slot keeps its own log, resumes after a reload and replays', async ({
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const slotJson = (name: string, title: string) => ({
    pages: [{ name: 'p1', elements: [{ type: 'text', name, title }] }],
  })
  const typeA = await post<Entity>(request, '/form-types', {
    title: uniqueName('E2E Slot A'),
    formJson: slotJson('a', 'First slot question'),
  })
  cleanup.track('/form-types', typeA.id)
  const typeB = await post<Entity>(request, '/form-types', {
    title: uniqueName('E2E Slot B'),
    formJson: slotJson('b', 'Second slot question'),
  })
  cleanup.track('/form-types', typeB.id)
  const batteryType = await post<Entity>(request, '/battery-types', {
    title: uniqueName('E2E History Battery'),
    formTypeIds: [typeA.id, typeB.id],
  })
  cleanup.track('/battery-types', batteryType.id)
  const battery = await post<Entity & { forms: { formId: string; order: number }[] }>(
    request,
    '/batteries',
    { batteryTypeId: batteryType.id, name: 'History battery' },
  )
  cleanup.track('/batteries', battery.id)
  const first = battery.forms.find((f) => f.order === 0)!

  await page.goto(`/take-battery/${battery.shareToken}`)
  await expect(page.getByText('Survey 1 of 2')).toBeVisible()
  await typeAnswer(page, 'First slot question', 'draft')
  await expect(rows(page)).toHaveCount(2)

  await page.reload()
  await expect(page.getByRole('textbox', { name: 'First slot question' })).toHaveValue('draft')
  await expect(rows(page)).toHaveCount(4)
  const box = page.getByRole('textbox', { name: 'First slot question' })
  await box.fill('final')
  await box.press('Tab')
  await expect(rows(page)).toHaveCount(5)
  await shoot(page, 'history-battery-slot')
  await page.getByRole('button', { name: 'Complete' }).click()

  // Slot 2 is a new form: its history starts empty.
  await expect(page.getByText('Survey 2 of 2')).toBeVisible()
  await expect(rows(page)).toHaveCount(1)
  await typeAnswer(page, 'Second slot question', 'two')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'All done!' })).toBeVisible()

  const saved = await get<{ answers: Record<string, unknown> }>(request, `/forms/${first.formId}`)
  const log = await get<FormEvent[]>(request, `/forms/${first.formId}/events`)
  expect(fold(log).at(-1)!.data).toEqual(saved.answers)
  expect(saved.answers).toEqual({ a: 'final' })
  // Completing a slot moves to the next one without a closed event: the log ends at submit.
  expect(log.map((e) => e.type)).toEqual([
    'started',
    'value_changed',
    'closed',
    'opened',
    'value_changed',
    'completed',
  ])

  await page.goto(`/forms/${first.formId}/replay`)
  const playback = page.getByRole('group', { name: 'Playback' })
  await playback.getByRole('button', { name: 'Forward' }).click()
  await expect(page.getByRole('textbox', { name: 'First slot question' })).toHaveValue('draft')
  await playback.getByRole('button', { name: 'End' }).click()
  await expect(page.getByRole('textbox', { name: 'First slot question' })).toHaveValue('final')
  expect(errors).toEqual([])
})
