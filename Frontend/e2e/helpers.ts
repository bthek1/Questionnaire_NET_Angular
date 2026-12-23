import { readFileSync } from 'node:fs'
import { expect, type Locator, type Page, type APIRequestContext } from '@playwright/test'

// E2E_BASE_URL picks the frontend. E2E_API_URL can point at anything that routes /api/auth to
// AuthApi and the rest of /api to FormApi, as the proxy does.
export const BASE_URL = process.env.E2E_BASE_URL ?? 'http://localhost:4200'
export const API = process.env.E2E_API_URL ?? `${BASE_URL}/api`
const SHOTS = 'test-results/screenshots'

// The suite's own account. auth.setup.ts registers it when registration is on;
// otherwise create it once with `just net-create-user e2e-owner@example.com`.
export const E2E_OWNER = { email: 'e2e-owner@example.com', password: 'e2e owner password' }
export const OWNER_STATE = 'test-results/.auth/owner.json'

// The owner's organisation, saved by auth.setup.ts. The public pages are under its id.
export const OWNER_TENANT = 'test-results/.auth/tenant.json'
const tenantId = () => (JSON.parse(readFileSync(OWNER_TENANT, 'utf8')) as { id: string }).id
export const publicPage = (path: string) => `/o/${tenantId()}${path}`
// Only links from before issue #22 are in the catalog, and a test cannot make one of those. So the
// lookup is answered here; TenantUrlTests and TenantSplitTests cover it on the server.
export const answerOldLink = (page: Page, token: string) =>
  page.route(`**/api/share-links/${token}`, (route) =>
    route.fulfill({ json: { tenantId: tenantId() } }),
  )
export const publicApi = (path: string) => `/tenants/${tenantId()}${path}`

// A second user in the owner's tenant. Registering always makes a new tenant, so create this
// account once, after the owner: just net-create-user e2e-colleague@example.com e2e-owner@example.com
export const E2E_COLLEAGUE = {
  email: 'e2e-colleague@example.com',
  password: 'e2e colleague password',
}

export type Entity = { id: string; shareToken: string; title?: string }

export function uniqueName(label: string): string {
  return `${label} ${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`
}

export function trackConsoleErrors(page: Page): string[] {
  const errors: string[] = []
  page.on('console', (msg) => {
    if (msg.type() === 'error') errors.push(msg.text())
  })
  page.on('pageerror', (err) => errors.push(err.message))
  return errors
}

export async function shoot(page: Page, name: string) {
  for (const [label, width] of [
    ['desktop', 1280],
    ['phone', 390],
  ] as const) {
    await page.setViewportSize({ width, height: 900 })
    await page.screenshot({
      path: `${SHOTS}/${name}-${label}.png`,
      fullPage: true,
      // Finishes CSS transitions (the history ring) so the shot shows where they end.
      animations: 'disabled',
    })
  }
  await page.setViewportSize({ width: 1280, height: 900 })
}

// Signal Forms bind a field in the first update pass, which can trail an in-app navigation
// by a few hundred ms. A fill before it throws NG0950 and is then overwritten, so wait for
// the `name` attribute that the pass sets.
export async function fill(field: Locator, value: string) {
  await expect(field).toHaveAttribute('name', /./)
  await field.fill(value)
}

// SurveyJS stores text answers on change/blur. Playwright fill() only fires
// input, so type real keys and Tab out to commit the value.
export async function typeAnswer(page: Page, label: string, value: string) {
  const box = page.getByRole('textbox', { name: label })
  await box.click()
  await box.pressSequentially(value)
  await box.press('Tab')
  await expect(box).toHaveValue(value)
}

/** Resolves once the batch that holds `value` is stored. The page's first batch holds only `StartForm`. */
export const answerStored = (page: Page, value: string) =>
  page.waitForResponse(
    (r) =>
      r.url().endsWith('/commands') &&
      r.status() === 204 &&
      !!r.request().postData()?.includes(value),
  )

// The access token lasts 5 minutes and the suite longer, so the API helpers renew it, as the app
// does. Without a session the renewal answers 401, which changes nothing.
const renewedAt = new WeakMap<APIRequestContext, number>()
export async function renewToken(request: APIRequestContext) {
  if (Date.now() - (renewedAt.get(request) ?? 0) < 4 * 60_000) return
  await request.post(`${API}/auth/token`)
  renewedAt.set(request, Date.now())
}

export async function post<T>(request: APIRequestContext, path: string, data: object): Promise<T> {
  await renewToken(request)
  const res = await request.post(`${API}${path}`, { data })
  expect(res.status(), await res.text()).toBe(201)
  return (await res.json()) as T
}

export async function get<T>(request: APIRequestContext, path: string): Promise<T> {
  await renewToken(request)
  const res = await request.get(`${API}${path}`)
  expect(res.ok(), await res.text()).toBeTruthy()
  return (await res.json()) as T
}

// The suite runs against a developer database, so every spec deletes what it
// created. Order matters: batteries before battery types before form types.
const CLEANUP_ORDER = ['/batteries', '/forms', '/battery-types', '/form-types'] as const
type Collection = (typeof CLEANUP_ORDER)[number]

export class Cleanup {
  private created: [Collection, string][] = []

  track(collection: Collection, id: string) {
    this.created.push([collection, id])
  }

  async run(request: APIRequestContext) {
    await renewToken(request)
    for (const collection of CLEANUP_ORDER) {
      for (const [c, id] of this.created) {
        if (c !== collection) continue
        const res = await request.delete(`${API}${c}/${id}`)
        expect([204, 404], `DELETE ${c}/${id}`).toContain(res.status())
      }
    }
    this.created = []
  }
}

export function idFromUrl(page: Page, pattern: RegExp): string {
  const match = page.url().match(pattern)
  expect(match, `no id in ${page.url()}`).not.toBeNull()
  return match![1]
}
