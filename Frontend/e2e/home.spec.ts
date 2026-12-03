import { test, expect } from '@playwright/test'

test('root redirects to the questionnaire types list', async ({ page }) => {
  await page.goto('/')
  await expect(page).toHaveURL(/\/questionnaire-types$/)
  await expect(page.getByRole('heading', { name: 'Questionnaire Types', level: 1 })).toBeVisible()
})
