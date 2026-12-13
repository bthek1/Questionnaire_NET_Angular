import { test, expect, type APIRequestContext, type Browser, type Page } from '@playwright/test'
import {
  answerStored,
  BASE_URL,
  Cleanup,
  post,
  trackConsoleErrors,
  typeAnswer,
  uniqueName,
  type Entity,
  publicPage,
} from './helpers'

// Two browsers on one form: how soon a change arrives, and what an idle page costs.

const surveyJson = {
  pages: [
    {
      name: 'p1',
      elements: [
        { type: 'text', name: 'name', title: 'Your name' },
        { type: 'text', name: 'city', title: 'City' },
      ],
    },
  ],
}
const CHANGES = 20
const TARGET_MS = 500

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

async function seedForm(request: APIRequestContext) {
  const type = await post<Entity>(request, '/form-types', {
    title: uniqueName('E2E Live'),
    formJson: surveyJson,
  })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', { formTypeId: type.id, name: 'Live run' })
  cleanup.track('/forms', form.id)
  return form
}

async function open(browser: Browser, token: string) {
  const context = await browser.newContext({
    baseURL: BASE_URL,
    storageState: { cookies: [], origins: [] },
  })
  const page = await context.newPage()
  const errors = trackConsoleErrors(page)
  await page.goto(publicPage(`/take/${token}`))
  await expect(page.getByRole('textbox', { name: 'City' })).toBeVisible()
  return { context, page, errors }
}

/** The time at which the page first shows `value` in the box, on the page's own clock. */
const shownAt = (page: Page, label: string, value: string) =>
  page.getByRole('textbox', { name: label }).evaluate(
    (el, value) =>
      new Promise<number>((resolve) => {
        const check = () =>
          (el as HTMLInputElement).value === value
            ? resolve(Date.now())
            : requestAnimationFrame(check)
        check()
      }),
    value,
  )

const percentile = (sorted: number[], p: number) =>
  sorted[Math.min(sorted.length - 1, Math.ceil(sorted.length * p) - 1)]

test('a change reaches the other browser in under half a second', async ({ browser, request }) => {
  test.setTimeout(180_000)
  const form = await seedForm(request)
  const ada = await open(browser, form.shareToken)
  const bob = await open(browser, form.shareToken)
  await typeAnswer(ada.page, 'Your name', 'warm up')
  await shownAt(bob.page, 'Your name', 'warm up')

  const times: number[] = []
  for (let i = 0; i < CHANGES; i++) {
    // Spread over the old 3 s timer, so a polling page cannot look fast by luck.
    await ada.page.waitForTimeout(137 * (i % 7))
    const box = ada.page.getByRole('textbox', { name: 'Your name' })
    await box.fill(`Ada ${i}`)
    const shown = shownAt(bob.page, 'Your name', `Ada ${i}`)
    const start = Date.now()
    await box.press('Tab')
    times.push((await shown) - start)
  }
  times.sort((a, b) => a - b)
  const [p50, p95] = [percentile(times, 0.5), percentile(times, 0.95)]
  console.log(`browser to browser, ${CHANGES} changes: p50 ${p50} ms, p95 ${p95} ms`)
  expect(p95).toBeLessThan(TARGET_MS)
  await ada.context.close()
  await bob.context.close()
})

test('a browser that was offline catches up, and its own change arrives', async ({
  browser,
  request,
}) => {
  const form = await seedForm(request)
  const ada = await open(browser, form.shareToken)
  const bob = await open(browser, form.shareToken)
  const box = (page: Page, name: string) => page.getByRole('textbox', { name })
  await typeAnswer(ada.page, 'Your name', 'Ada')
  await expect(box(bob.page, 'Your name')).toHaveValue('Ada')

  await bob.context.setOffline(true)
  await typeAnswer(bob.page, 'City', 'Perth')
  const stored = answerStored(ada.page, 'Ada Lovelace')
  await box(ada.page, 'Your name').clear()
  await typeAnswer(ada.page, 'Your name', 'Ada Lovelace')
  await stored
  await bob.context.setOffline(false)

  // Sooner than the 30 s load of an open page.
  await expect(box(bob.page, 'Your name')).toHaveValue('Ada Lovelace', { timeout: 15_000 })
  await expect(box(ada.page, 'City')).toHaveValue('Perth', { timeout: 15_000 })
  await ada.context.close()
  await bob.context.close()
})

test('an idle form makes few requests, and none while hidden', async ({ browser, request }) => {
  test.setTimeout(120_000)
  const form = await seedForm(request)
  const { context, page } = await open(browser, form.shareToken)
  // Past the page load and the send of its first events.
  await page.waitForTimeout(4000)
  let requests = 0
  page.on('request', (r) => {
    if (r.url().includes('/api/')) requests++
  })
  await page.waitForTimeout(30_000)
  const visible = requests * 2

  await page.evaluate(() => {
    Object.defineProperty(document, 'hidden', { get: () => true, configurable: true })
    Object.defineProperty(document, 'visibilityState', {
      get: () => 'hidden',
      configurable: true,
    })
    document.dispatchEvent(new Event('visibilitychange'))
  })
  requests = 0
  await page.waitForTimeout(30_000)
  console.log(`idle requests per minute: ${visible} visible, ${requests * 2} hidden`)
  expect(visible).toBeLessThanOrEqual(2)
  expect(requests).toBe(0)
  await context.close()
})
