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
  publicApi,
  publicPage,
} from './helpers'
import { fold, type RespondentCommand } from '../forms/src/app/lib/respondent-commands'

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

  await page.goto(publicPage(`/take/${form.shareToken}`))
  await expect(page.getByText('Your name')).toBeVisible()
  await expect(rows(page)).toHaveCount(1)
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

  // Look at the state right after "Mood = good": page 1, mood good. Looking logs nothing.
  await rows(page).nth(2).click()
  await expect(page.getByRole('textbox', { name: 'Your name' })).toHaveValue('Ada')
  await expect(page.getByRole('radio', { name: 'Good' })).toBeChecked()
  await expect(page.getByTestId('history-viewing')).toContainText('Viewing #2')
  await expect(rows(page)).toHaveCount(5)
  await expect(rows(page).nth(2)).toHaveAttribute('aria-current', 'step')
  await shoot(page, 'history-viewing')

  // Back to latest returns to page 2 and logs nothing; then look at #2 again.
  await page.getByRole('button', { name: 'Back to latest' }).click()
  await expect(page.getByTestId('history-viewing')).toBeHidden()
  await expect(page.getByRole('textbox', { name: 'Notes' })).toBeVisible()
  await expect(rows(page)).toHaveCount(5)
  await rows(page).nth(2).click()
  await expect(page.getByTestId('history-viewing')).toContainText('Viewing #2')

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
  // Looking back twice logged one jump, at the submit from #2, with the page moved since.
  const log = await get<RespondentCommand[]>(request, `/forms/${form.id}/commands`)
  expect(log.filter((e) => e.command === 'JumpTo').map((e) => e.payload)).toEqual([{ toSeq: 2 }])
  expect(log.slice(-3).map((e) => e.command)).toEqual(['JumpTo', 'ChangePage', 'CompleteForm'])
  expect(fold(log).at(-1)!.data).toEqual(saved.answers)
  expect(errors).toEqual([])
})

test('going back a long way keeps the past timeline at full height', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const form = await seedForm(request)
  // A fake clock, to stop the rewind on a frame.
  await page.clock.install()

  await page.goto(publicPage(`/take/${form.shareToken}`))
  await typeAnswer(page, 'Your name', 'Ada')
  for (const mood of ['Good', 'Bad', 'Good', 'Bad']) {
    await page.getByText(mood, { exact: true }).click()
  }
  // Newest first: four moods (#2 to #5), Ada, Start. Back to "Ada", then change the name.
  await expect(rows(page)).toHaveCount(6)
  await page.clock.pauseAt(Date.now() + 60_000)
  await rows(page).nth(4).click()
  // The rewind passes each mood on the way: #4 (Good), then #3 (Bad), then lands on #1.
  const travel = page.getByTestId('history-travel')
  await page.clock.runFor(1)
  await expect(travel).toHaveText(/Rewinding\s+to #1, at #4/)
  await expect(page.getByRole('radio', { name: 'Good' })).toBeChecked()
  await expect(rows(page).nth(1)).toHaveAttribute('aria-current', 'step')
  await shoot(page, 'history-rewind')
  await page.clock.runFor(150)
  await expect(travel).toHaveText(/#3$/)
  await expect(page.getByRole('radio', { name: 'Bad' })).toBeChecked()
  await page.clock.resume()
  await expect(travel).toBeHidden()
  await expect(page.getByTestId('history-viewing')).toContainText('Viewing #1')
  await expect(page.getByRole('radio', { name: 'Good' })).not.toBeChecked()
  await page.getByRole('textbox', { name: 'Your name' }).fill('Bo')
  await page.getByRole('textbox', { name: 'Your name' }).press('Tab')

  // Rows: Bo, Ada, Start. The four moods are past points, one row apart.
  await expect(rows(page)).toHaveCount(3)
  const points = panel(page).getByTestId('history-point')
  await expect(points).toHaveCount(4)
  const tops = await points.evaluateAll((els) => els.map((e) => e.getBoundingClientRect().top))
  for (let i = 1; i < tops.length; i++) expect(tops[i - 1] - tops[i]).toBe(40)
  // The branch reaches above the newest row, and the graph stays level with the rows.
  const newest = (await rows(page).first().boundingBox())!
  expect(tops.at(-1)!).toBeLessThan(newest.y)
  const dot = (await panel(page).locator('svg circle:not([r="8"])').first().boundingBox())!
  expect(Math.abs(dot.y + dot.height / 2 - (newest.y + newest.height / 2))).toBeLessThan(1)
  await shoot(page, 'history-long-branch')
  expect(errors).toEqual([])
})

test('a reload restores answers, page and history from the stored log', async ({
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const form = await seedForm(request)

  await page.goto(publicPage(`/take/${form.shareToken}`))
  await typeAnswer(page, 'Your name', 'Ada')
  await page.getByText('Good', { exact: true }).click()
  await page.getByRole('button', { name: 'Next' }).click()
  await expect(page.getByRole('textbox', { name: 'Notes' })).toBeVisible()
  await expect(rows(page)).toHaveCount(4)

  // Page hide sends the queue with a keepalive fetch; a reload hides the page.
  // The unload records CloseForm, and the reloaded page records OpenForm.
  await page.reload()
  await expect(page.getByRole('textbox', { name: 'Notes' })).toBeVisible()
  await expect(rows(page)).toHaveCount(6)
  await expect(rows(page).nth(0)).toContainText('Opened')
  await expect(rows(page).nth(1)).toContainText('Closed')
  await expect(rows(page).nth(4)).toContainText('Ada')
  await page.getByRole('button', { name: 'Previous' }).click()
  await expect(page.getByRole('textbox', { name: 'Your name' })).toHaveValue('Ada')
  await expect(page.getByRole('radio', { name: 'Good' })).toBeChecked()
  await shoot(page, 'history-resumed')

  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()

  const log = await get<{ seq: number; command: string }[]>(
    request,
    publicApi(`/forms/by-token/${form.shareToken}/commands`),
  )
  expect(log.map((e) => e.seq)).toEqual(log.map((_, i) => i))
  expect(log[0].command).toBe('StartForm')
  expect(log.map((e) => e.command).filter((t) => t === 'CloseForm' || t === 'OpenForm')).toEqual([
    'CloseForm',
    'OpenForm',
  ])
  expect(log.at(-1)!.command).toBe('CompleteForm')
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

  await page.goto(publicPage(`/take/${form.shareToken}`))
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
  // The edit after looking back logs the jump: "good" moves to a branch of its own.
  await expect(panel(page).locator('[data-overwritten]')).toHaveCount(1)
  await shoot(page, 'history-graph')
  await page.setViewportSize({ width: 390, height: 900 })
  await page.getByRole('button', { name: /History \(\d+\)/ }).click()
  await page.screenshot({ path: 'test-results/screenshots/history-graph-drawer-phone.png' })
  await page.getByRole('button', { name: 'Close' }).click()
  await page.setViewportSize({ width: 1280, height: 900 })
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()

  const saved = await get<{ answers: Record<string, unknown> }>(request, `/forms/${form.id}`)
  const log = await get<RespondentCommand[]>(request, `/forms/${form.id}/commands`)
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

  // Before the jump back: "good" is an overwritten branch, and "bad" restores mood = bad.
  await expect(panel(page).locator('[data-overwritten]')).toContainText(['good'])
  await panel(page).getByTestId('history-row').filter({ hasText: 'bad' }).click()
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

  await page.goto(publicPage(`/take-battery/${battery.shareToken}`))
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
  const log = await get<RespondentCommand[]>(request, `/forms/${first.formId}/commands`)
  expect(fold(log).at(-1)!.data).toEqual(saved.answers)
  expect(saved.answers).toEqual({ a: 'final' })
  // Completing a slot moves to the next one without a CloseForm command: the log ends at submit.
  expect(log.map((e) => e.command)).toEqual([
    'StartForm',
    'ChangeAnswer',
    'CloseForm',
    'OpenForm',
    'ChangeAnswer',
    'CompleteForm',
  ])

  await page.goto(`/forms/${first.formId}/replay`)
  const playback = page.getByRole('group', { name: 'Playback' })
  await playback.getByRole('button', { name: 'Forward' }).click()
  await expect(page.getByRole('textbox', { name: 'First slot question' })).toHaveValue('draft')
  await playback.getByRole('button', { name: 'End' }).click()
  await expect(page.getByRole('textbox', { name: 'First slot question' })).toHaveValue('final')
  expect(errors).toEqual([])
})
