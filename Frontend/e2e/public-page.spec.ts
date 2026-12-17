import { test, expect } from '@playwright/test'
import {
  BASE_URL,
  Cleanup,
  E2E_OWNER,
  post,
  publicPage,
  shoot,
  trackConsoleErrors,
  uniqueName,
  type Entity,
} from './helpers'

const cleanup = new Cleanup()
test.afterEach(async ({ request }) => cleanup.run(request))

const surveyJson = {
  pages: [{ name: 'p1', elements: [{ type: 'text', name: 'q1', title: 'Your name' }] }],
}

test('the owner finds the link to the public page, and a visitor opens it', async ({
  page,
  browser,
  request,
}) => {
  const errors = trackConsoleErrors(page)
  const title = uniqueName('E2E Public page')
  const type = await post<Entity>(request, '/form-types', { title, formJson: surveyJson })
  cleanup.track('/form-types', type.id)
  const form = await post<Entity>(request, '/forms', { formTypeId: type.id })
  cleanup.track('/forms', form.id)

  await page.goto('/account')
  const link = page.getByTestId('public-page')
  const url = `${new URL(page.url()).origin}${publicPage('/forms')}`
  await expect(link).toHaveAttribute('href', url)
  await expect(page.getByRole('button', { name: 'Copy Link' })).toBeVisible()
  await shoot(page, 'account-public-page')

  const context = await browser.newContext({
    baseURL: BASE_URL,
    storageState: { cookies: [], origins: [] },
  })
  const visitor = await context.newPage()
  const visitorErrors = trackConsoleErrors(visitor)
  await visitor.goto(url)
  await expect(visitor.getByRole('row').filter({ hasText: title })).toBeVisible()
  await expect(visitor.getByText(E2E_OWNER.email)).toHaveCount(0)
  await shoot(visitor, 'public-forms')
  await visitor.getByRole('link', { name: 'See the public batteries' }).click()
  await expect(visitor).toHaveURL(new RegExp(`${publicPage('/batteries')}$`))
  await shoot(visitor, 'public-batteries')

  // Without the link: the forms and batteries of every organisation, without any name.
  await visitor.goto('/')
  await expect(visitor).toHaveURL(/\/forms$/)
  await visitor.getByRole('searchbox').fill(title)
  const row = visitor.getByRole('row').filter({ hasText: title })
  await expect(row).toBeVisible()
  await expect(visitor.getByRole('row')).toHaveCount(2)
  await shoot(visitor, 'all-forms')
  await expect(row.getByRole('link', { name: 'Open' })).toHaveAttribute(
    'href',
    publicPage(`/take/${form.shareToken}`),
  )
  await visitor.getByRole('link', { name: '+ New Form' }).click()
  await expect(visitor.getByLabel('Form Type').locator('option', { hasText: title })).toHaveCount(1)
  await shoot(visitor, 'all-new-form')
  await visitor.getByRole('link', { name: 'Batteries' }).click()
  await expect(visitor).toHaveURL(/\/batteries$/)
  await expect(visitor.getByRole('heading', { name: 'Batteries', level: 1 })).toBeVisible()
  await expect(visitor.getByRole('alert')).toHaveCount(0)
  await shoot(visitor, 'all-batteries')

  await visitor.goto('/o/00000000-0000-4000-8000-000000000000/forms')
  await expect(visitor.getByText('Organisation not found.')).toBeVisible()
  await expect(visitor.getByRole('link', { name: '+ New Form' })).toBeHidden()
  await shoot(visitor, 'public-unknown')
  await context.close()

  expect(errors).toEqual([])
  // The 401 from /auth/token, and the 404 of the unknown organisation.
  expect(visitorErrors.filter((e) => !/401|404/.test(e))).toEqual([])
})
