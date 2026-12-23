import { test, expect, type APIRequestContext } from '@playwright/test'
import {
  API,
  Cleanup,
  post,
  shoot,
  trackConsoleErrors,
  uniqueName,
  type Entity,
  publicApi,
} from './helpers'

// The owner's activity page: recent respondent events, one card per form, newest first.

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

const surveyJson = {
  pages: [{ name: 'p1', elements: [{ type: 'text', name: 'mood', title: 'Mood today' }] }],
}

async function appendCommands(request: APIRequestContext, form: Entity, values: string[]) {
  // 90 s apart, ending now, so the timeline shows real gaps.
  const at = (seq: number) => new Date(Date.now() - (values.length - seq) * 90_000).toISOString()
  const events = [
    { seq: 0, command: 'StartForm', at: at(0), payload: { data: {}, pageNo: 0, formHash: 'e2e' } },
    ...values.map((value, i) => ({
      seq: i + 1,
      command: 'ChangeAnswer',
      at: at(i + 1),
      payload: { name: 'mood', title: 'Mood today', value },
    })),
  ]
  const res = await request.post(
    `${API}${publicApi(`/forms/by-token/${form.shareToken}/commands`)}`,
    {
      data: { commands: events },
    },
  )
  expect(res.status(), await res.text()).toBe(204)
}

test('lists recent events grouped by form, newest form first', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const type = await post<Entity>(request, '/form-types', {
    title: uniqueName('E2E Activity'),
    formJson: surveyJson,
  })
  cleanup.track('/form-types', type.id)
  const older = await post<Entity>(request, '/forms', { formTypeId: type.id, name: 'Ada' })
  const newer = await post<Entity>(request, '/forms', { formTypeId: type.id, name: 'Bo' })
  cleanup.track('/forms', older.id)
  cleanup.track('/forms', newer.id)
  await appendCommands(request, older, ['calm'])
  await appendCommands(request, newer, ['good', 'great'])

  await page.goto('/form-types')
  await page.getByRole('link', { name: 'Activity' }).click()
  await expect(page.getByRole('heading', { name: 'Activity', exact: true })).toBeVisible()

  const cards = page.getByTestId('activity-group')
  await expect(cards.first().getByRole('heading')).toHaveText(`${type.title} - Bo`)
  await expect(cards.nth(1).getByRole('heading')).toHaveText(`${type.title} - Ada`)

  const bo = cards.first()
  await expect(bo.getByText('In progress')).toBeVisible()
  await expect(bo.getByText('3 events')).toBeVisible()
  await expect(bo.getByTestId('activity-event')).toHaveText([
    /Mood today\s*great/,
    /Mood today\s*good/,
    /Start/,
  ])
  await expect(bo.getByTestId('activity-gap')).toHaveText(['2m', '2m'])
  await shoot(page, 'activity')

  await bo.getByRole('link', { name: 'Replay' }).click()
  await expect(page).toHaveURL(new RegExp(`/forms/${newer.id}/replay$`))
  expect(errors).toEqual([])
})

test('a long timeline opens at the newest event and links older ones to the replay', async ({
  page,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const type = await post<Entity>(request, '/form-types', {
    title: uniqueName('E2E Activity long'),
    formJson: surveyJson,
  })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', { formTypeId: type.id, name: 'Long' })
  cleanup.track('/forms', form.id)
  // 13 events: the card shows the newest 10 and points to the replay for the other 3.
  await appendCommands(
    request,
    form,
    Array.from({ length: 12 }, (_, i) => `answer ${i + 1}`),
  )

  await page.setViewportSize({ width: 390, height: 900 })
  await page.goto('/activity')
  const card = page.getByTestId('activity-group').first()
  await expect(card.getByRole('heading')).toHaveText(`${type.title} - Long`)
  await expect(card.getByTestId('activity-event')).toHaveCount(10)

  // flex-row-reverse starts the scroll at the newest end, with no script.
  const newest = card.getByTestId('activity-event').first()
  await expect(newest).toContainText('answer 12')
  await expect(newest).toBeInViewport()
  await expect(card.getByTestId('activity-event').last()).not.toBeInViewport()
  // Not shoot(): resizing the viewport moves the scroll position this test checks.
  await page.screenshot({ path: 'test-results/screenshots/activity-long-phone.png' })

  const timeline = card.getByTestId('activity-timeline')
  await timeline.evaluate((el) => el.scrollTo({ left: -el.scrollWidth }))
  const older = card.getByRole('link', { name: '3 more in the replay' })
  await expect(older).toBeInViewport()
  await page.screenshot({ path: 'test-results/screenshots/activity-long-oldest-phone.png' })

  await older.click()
  await expect(page).toHaveURL(new RegExp(`/forms/${form.id}/replay$`))
  expect(errors).toEqual([])
})
