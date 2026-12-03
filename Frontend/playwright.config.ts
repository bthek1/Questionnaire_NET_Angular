import { defineConfig, devices } from '@playwright/test'

// E2E_BASE_URL and E2E_WEB_CMD let the same parity suite drive the React app
// (default) or the Angular app. See AGENTS.md "E2E".
const baseURL = process.env.E2E_BASE_URL ?? 'http://localhost:5173'

export default defineConfig({
  testDir: './e2e',
  outputDir: 'test-results/artifacts',
  fullyParallel: false,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 2 : 0,
  workers: 1,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL,
    trace: 'on-first-retry',
  },
  projects: [
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'] },
    },
  ],
  webServer: {
    command: process.env.E2E_WEB_CMD ?? 'VITE_API_BASE_URL=/api pnpm dev',
    url: baseURL,
    reuseExistingServer: !process.env.CI,
  },
})
