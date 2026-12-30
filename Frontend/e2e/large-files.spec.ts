import { test, expect } from '@playwright/test'
import { fold, type RespondentCommand } from '../forms/src/app/lib/respondent-commands'
import {
  Cleanup,
  get,
  post,
  publicPage,
  shoot,
  trackConsoleErrors,
  typeAnswer,
  answerStored,
  uniqueName,
  type Entity,
} from './helpers'

// A photo of up to 5 MB is an answer like any other: stored at once, and there after a reload.
// A larger one gets a message, and the answers after it are still stored.

const MB = 1024 * 1024
const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

const photo = (name: string, size: number) => ({
  name,
  mimeType: 'application/pdf',
  // Not all zeros: the database would compress those to nothing.
  buffer: Buffer.from(Uint8Array.from({ length: size }, (_, i) => (i * 7919) >> 5)),
})

test('stores a 5 MB file at once and explains a larger one', async ({ page, request }) => {
  const errors = trackConsoleErrors(page)
  const formJson = {
    elements: [
      { type: 'file', name: 'photo', title: 'Your photo' },
      { type: 'file', name: 'more', title: 'More photos', allowMultiple: true },
      { type: 'text', name: 'q1', title: 'Your name' },
    ],
  }
  const type = await post<Entity>(request, '/form-types', { title: uniqueName('Photos'), formJson })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', { formTypeId: type.id, name: 'Photos' })
  const log = () => get<RespondentCommand[]>(request, `/forms/${form.id}/commands`)
  await page.goto(publicPage(`/take/${form.shareToken}`))

  // Through the button: SurveyJS renders other file inputs that do nothing here.
  const choose = async (
    question: string,
    files: ReturnType<typeof photo> | ReturnType<typeof photo>[],
  ) => {
    const chooser = page.waitForEvent('filechooser')
    await page
      .locator(`[data-name="${question}"]`)
      .getByLabel('Select File', { exact: true })
      .click()
    await (await chooser).setFiles(files)
  }
  await choose('photo', photo('huge.pdf', 5 * MB + 1))
  await expect(page.getByText('The file size should not exceed 5.00 MB.')).toBeVisible()

  const stored = answerStored(page, 'photo.pdf')
  await choose('photo', photo('photo.pdf', 5 * MB))
  await stored

  await choose('more', [photo('a.pdf', 3 * MB), photo('b.pdf', 3 * MB)])
  await expect(page.getByText('at most 5 MB together')).toBeVisible()
  await shoot(page, 'large-file-refused')

  const name = answerStored(page, 'Ada')
  await typeAnswer(page, 'Your name', 'Ada')
  await name

  await page.reload()
  await expect(page.getByRole('textbox', { name: 'Your name' })).toHaveValue('Ada')
  await expect(page.getByText('photo.pdf').first()).toBeVisible()
  await shoot(page, 'large-file-resumed')

  const submitted = page.waitForResponse((r) => r.url().endsWith('/submit'))
  await page.getByRole('button', { name: 'Complete' }).click()
  expect((await submitted).ok()).toBe(true)
  const { answers } = await get<{ answers: Record<string, unknown> }>(request, `/forms/${form.id}`)
  expect(Object.keys(answers).sort()).toEqual(['photo', 'q1'])
  expect(fold(await log()).at(-1)!.data).toEqual(answers)

  await page.goto('/activity')
  await expect(page.getByText('photo.pdf').first()).toBeVisible()
  expect(errors).toEqual([])
})

test('says so when the server takes no more changes, and still submits', async ({
  page,
  request,
}) => {
  const formJson = { elements: [{ type: 'text', name: 'q1', title: 'Your name' }] }
  const type = await post<Entity>(request, '/form-types', { title: uniqueName('Full'), formJson })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', { formTypeId: type.id, name: 'Full' })
  // Filling 50 MB for real is a backend test.
  await page.route('**/commands', (route) =>
    route.request().method() === 'POST'
      ? route.fulfill({
          status: 400,
          contentType: 'application/problem+json',
          body: JSON.stringify({ detail: 'A form stores at most 50 MB of changes.' }),
        })
      : route.continue(),
  )
  await page.goto(publicPage(`/take/${form.shareToken}`))
  await typeAnswer(page, 'Your name', 'Ada')
  await expect(page.getByTestId('answers-refused')).toContainText('at most 50 MB')
  await shoot(page, 'answers-refused')
  await page.getByRole('button', { name: 'Complete' }).click()
  await expect(page.getByRole('heading', { name: 'Thank you!' })).toBeVisible()
  const { answers } = await get<{ answers: Record<string, unknown> }>(request, `/forms/${form.id}`)
  expect(answers).toEqual({ q1: 'Ada' })
})
