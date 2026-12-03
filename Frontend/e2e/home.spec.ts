import { test, expect } from '@playwright/test'

test('root redirects to the form types list', async ({ page }) => {
  await page.goto('/')
  await expect(page).toHaveURL(/\/form-types$/)
  await expect(page.getByRole('heading', { name: 'Form Types', level: 1 })).toBeVisible()
})
