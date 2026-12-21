import { defineConfig, devices } from '@playwright/test'
import { OWNER_STATE } from './e2e/helpers'

// E2E_BASE_URL points the suite at an already running app, for example a deployment.
const baseURL = process.env.E2E_BASE_URL ?? 'http://localhost:4200'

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
    { name: 'setup', testMatch: /auth\.setup\.ts/ },
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'], storageState: OWNER_STATE },
      dependencies: ['setup'],
    },
  ],
  // Two apps: the Forms dev server proxies /auth to the auth app's (issue #28). With
  // E2E_BASE_URL, both are checked through that one origin.
  // corepack, not pnpm: Node 24 from .nvmrc ships no global pnpm.
  webServer: [
    {
      command: 'COREPACK_ENABLE_DOWNLOAD_PROMPT=0 corepack pnpm start:auth',
      url: process.env.E2E_BASE_URL ? `${baseURL}/auth/login` : 'http://localhost:4201/auth/login',
      reuseExistingServer: !process.env.CI,
    },
    {
      command: 'COREPACK_ENABLE_DOWNLOAD_PROMPT=0 corepack pnpm start',
      url: baseURL,
      reuseExistingServer: !process.env.CI,
    },
  ],
})
