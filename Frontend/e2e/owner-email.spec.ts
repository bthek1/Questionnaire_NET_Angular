import { expect, test } from '@playwright/test'
import { API, Cleanup, E2E_OWNER, get, post, uniqueName, type Entity, publicPage } from './helpers'

const cleanup = new Cleanup()

test.afterEach(async ({ request }) => cleanup.run(request))

test('a visitor submits, and the link in the owner email opens the results', async ({
  page,
  request,
  browser,
}) => {
  const broker = await get<{ enabled: boolean }>(request, '/dev/broker')
  test.skip(!broker.enabled, 'the API runs without RABBITMQ_URL (just dev sets it)')

  const title = uniqueName('Owner email')
  const type = await post<Entity>(request, '/form-types', {
    title,
    formJson: { pages: [{ elements: [{ type: 'text', name: 'q1', title: 'Question 1' }] }] },
  })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', { formTypeId: type.id })
  cleanup.track('/forms', form.id)

  const visitor = await browser.newContext({ storageState: { cookies: [], origins: [] } })
  const take = await visitor.newPage()
  await take.goto(publicPage(`/take/${form.shareToken}`))
  await take.getByRole('button', { name: 'Complete' }).click()
  await expect(take.getByRole('heading', { name: 'Thank you!' })).toBeVisible()

  // Other specs submit forms of this owner too, and the mailbox keeps only the latest email.
  const latest = async () => {
    const res = await request.get(`${API}/auth/dev/mailbox/${E2E_OWNER.email}`)
    return res.ok() ? ((await res.json()) as { kind: string; secret: string }) : null
  }
  await expect
    .poll(async () => (await latest())?.secret, { timeout: 15_000 })
    .toContain(`/forms/${form.id}/results`)
  const mail = (await latest())!
  expect(mail.kind).toBe('A form was submitted')

  await page.goto(new URL(mail.secret).pathname)
  await expect(page.getByRole('heading', { name: title })).toBeVisible()
  await visitor.close()
})
