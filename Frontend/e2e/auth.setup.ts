import { writeFileSync } from 'node:fs'
import { test as setup, expect } from '@playwright/test'
import { API, E2E_OWNER, OWNER_STATE, OWNER_TENANT, renewToken } from './helpers'

// Runs once before the suite (project "setup" in playwright.config.ts). Every
// spec then starts signed in as the e2e owner, in the browser and in `request`.
setup('sign in the e2e owner', async ({ request }) => {
  const register = await request.post(`${API}/auth/register`, { data: E2E_OWNER })
  // 400 when the owner exists from an earlier run.
  expect([200, 400], await register.text()).toContain(register.status())

  const login = await request.post(`${API}/auth/login?useCookies=true`, { data: E2E_OWNER })
  expect(login.status(), await login.text()).toBe(200)
  await renewToken(request)
  await request.storageState({ path: OWNER_STATE })

  const me = (await (await request.get(`${API}/auth/me`)).json()) as { tenantId: string }
  writeFileSync(OWNER_TENANT, JSON.stringify({ id: me.tenantId }))
})
