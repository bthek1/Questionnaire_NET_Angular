import { test, expect, type APIRequestContext } from '@playwright/test'
import { API, Cleanup, post, shoot, trackConsoleErrors, uniqueName, type Entity } from './helpers'

// The owner's activity page: recent respondent events, one card per form, newest first.

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

const surveyJson = {
  pages: [{ name: 'p1', elements: [{ type: 'text', name: 'mood', title: 'Mood today' }] }],
}

async function appendEvents(request: APIRequestContext, form: Entity, values: string[]) {
  // 90 s apart, ending now, so the timeline shows real gaps.
  const at = (seq: number) => new Date(Date.now() - (values.length - seq) * 90_000).toISOString()
  const events = [
    { seq: 0, type: 'started', at: at(0), payload: { data: {}, pageNo: 0, formHash: 'e2e' } },
    ...values.map((value, i) => ({
      seq: i + 1,
      type: 'value_changed',
      at: at(i + 1),
      payload: { name: 'mood', title: 'Mood today', value },
    })),
  ]
  const res = await request.post(`${API}/forms/by-token/${form.shareToken}/events`, {
    data: { events },
  })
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
  await appendEvents(request, older, ['calm'])
  await appendEvents(request, newer, ['good', 'great'])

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
