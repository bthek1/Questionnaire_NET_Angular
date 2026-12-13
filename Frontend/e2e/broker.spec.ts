import { test, expect } from '@playwright/test'
import { get, shoot, trackConsoleErrors } from './helpers'

// The RabbitMQ page, against the broker of the running API.

test('shows the connections, channels and queues of the running API', async ({ page, request }) => {
  const broker = await get<{ enabled: boolean }>(request, '/dev/broker')
  test.skip(!broker.enabled, 'The API runs without RABBITMQ_URL (just net-dev).')
  const errors = trackConsoleErrors(page)

  await page.goto('/form-types')
  await page.getByRole('link', { name: 'RabbitMQ' }).click()
  await expect(page.getByRole('heading', { name: 'RabbitMQ', exact: true })).toBeVisible()

  const diagram = page.getByTestId('broker-diagram')
  await expect(diagram).toContainText('owner-email.dead')
  await expect(diagram).toContainText('form.*')
  await expect(page.getByTestId('broker-connections')).toContainText('OwnerEmailWorker')
  await expect(page.getByTestId('broker-channels')).toContainText('OutboxDispatcher')
  await expect(page.getByTestId('broker-exchanges')).toContainText('form.submitted')
  await expect(page.getByTestId('broker-settings')).toContainText('Default queue type')

  const queue = page
    .getByTestId('broker-queues')
    .getByRole('row')
    .filter({ hasText: 'x-delivery-limit' })
  await queue.getByText(/\d+ arguments/).click()
  await expect(queue.getByText('x-delivery-limit')).toBeVisible()
  // The sticky header would sit in the middle of a full page shot.
  await page.evaluate(() => window.scrollTo(0, 0))
  await shoot(page, 'broker')

  // It refreshes by itself.
  const readAt = page.getByTestId('broker-read-at')
  const first = await readAt.getAttribute('datetime')
  await expect(readAt).not.toHaveAttribute('datetime', first!, { timeout: 10_000 })
  expect(errors).toEqual([])
})
