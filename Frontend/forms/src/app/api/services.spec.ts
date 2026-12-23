import { TestBed } from '@angular/core/testing'
import type { HttpTestingController } from '@angular/common/http/testing'
import { firstValueFrom } from 'rxjs'
import { AuthService } from '@shared/api/auth.service'
import { BatteriesService } from './batteries.service'
import { BatteryTypesService } from './battery-types.service'
import { BrokerService } from './broker.service'
import { CommandLogService } from './command-log.service'
import { FormTypesService } from './form-types.service'
import { FormsService } from './forms.service'
import { PublicService } from './public.service'
import { TenantService } from './tenant.service'
import { expectRequest, setupHttp } from './testing'

let http: HttpTestingController
beforeEach(() => {
  http = setupHttp()
})
afterEach(() => http.verify())

describe('FormTypesService', () => {
  const api = () => TestBed.inject(FormTypesService)
  const base = '/api/form-types'

  it('lists', async () => {
    const page = { items: [{ id: '1' }], total: 1, page: 1, pageSize: 25 }
    const query = { sort: 'title', search: 'mood' }
    const url = `${base}?sort=title&search=mood`
    const { result } = await expectRequest(http, api().list(query), 'GET', url, page)
    expect(result).toEqual(page)
  })

  it('gets one', async () => {
    const { result } = await expectRequest(http, api().get('1'), 'GET', `${base}/1`, { id: '1' })
    expect(result).toEqual({ id: '1' })
  })

  it('creates', async () => {
    const payload = { title: 'T', formJson: { pages: [] }, isPublic: false }
    const { req } = await expectRequest(http, api().create(payload), 'POST', base, { id: '1' })
    expect(req.body).toEqual(payload)
  })

  it('patches', async () => {
    const { req } = await expectRequest(
      http,
      api().update('1', { title: 'N', isPublic: true }),
      'PATCH',
      `${base}/1`,
      {},
    )
    expect(req.body).toEqual({ title: 'N', isPublic: true })
  })

  it('deletes', async () => {
    await expectRequest(http, api().delete('1'), 'DELETE', `${base}/1`)
  })

  it('gets the types to create from', async () => {
    const list = [{ id: 'a', title: 'A', isPublic: true }]
    const { result } = await expectRequest(http, api().options(), 'GET', `${base}/options`, list)
    expect(result).toEqual(list)
  })
})

describe('FormsService', () => {
  const api = () => TestBed.inject(FormsService)
  const base = '/api/forms'

  it('lists a page, with only the parameters it was given', async () => {
    const page = { items: [{ id: 'a' }], total: 1, page: 1, pageSize: 25 }
    const { result } = await expectRequest(http, api().list(), 'GET', base, page)
    expect(result).toEqual(page)
    const query = { page: 2, sort: '-name', search: 'a&b', status: 'pending', formTypeId: 't1' }
    const url = `${base}?page=2&sort=-name&search=a%26b&status=pending&formTypeId=t1`
    await expectRequest(http, api().list(query), 'GET', url, page)
  })

  it('counts the forms of each type', async () => {
    const counts = [{ formTypeId: 't1', title: 'Mood', count: 2 }]
    const { result } = await expectRequest(http, api().counts(), 'GET', `${base}/counts`, counts)
    expect(result).toEqual(counts)
  })

  it('gets one', async () => {
    await expectRequest(http, api().get('a'), 'GET', `${base}/a`, {})
  })

  it('creates and renames', async () => {
    const created = await expectRequest(
      http,
      api().create({ formTypeId: 't', name: 'n' }),
      'POST',
      base,
      {},
    )
    expect(created.req.body).toEqual({ formTypeId: 't', name: 'n' })
    const renamed = await expectRequest(
      http,
      api().update('a', { name: 'm' }),
      'PATCH',
      `${base}/a`,
      {},
    )
    expect(renamed.req.body).toEqual({ name: 'm' })
  })

  it('deletes', async () => {
    await expectRequest(http, api().delete('a'), 'DELETE', `${base}/a`)
  })

  it('lists recent activity with a limit', async () => {
    const { result } = await expectRequest(
      http,
      api().activity(20),
      'GET',
      `${base}/activity?limit=20`,
      [],
    )
    expect(result).toEqual([])
  })

  it('lists the event log by form id', async () => {
    const { result } = await expectRequest(
      http,
      api().listCommandsForForm('a'),
      'GET',
      `${base}/a/commands`,
      [],
    )
    expect(result).toEqual([])
  })
})

describe('BatteryTypesService', () => {
  const api = () => TestBed.inject(BatteryTypesService)
  const base = '/api/battery-types'

  it('lists and gets', async () => {
    await expectRequest(http, api().list(), 'GET', base, {})
    await expectRequest(http, api().list({ page: 2 }), 'GET', `${base}?page=2`, {})
    await expectRequest(http, api().get('b'), 'GET', `${base}/b`, {})
  })

  it('creates and updates', async () => {
    const created = await expectRequest(
      http,
      api().create({ title: 'B', formTypeIds: ['x'] }),
      'POST',
      base,
      {},
    )
    expect(created.req.body).toEqual({ title: 'B', formTypeIds: ['x'] })
    const updated = await expectRequest(
      http,
      api().update('b', { formTypeIds: ['y', 'x'] }),
      'PATCH',
      `${base}/b`,
      {},
    )
    expect(updated.req.body).toEqual({ formTypeIds: ['y', 'x'] })
  })

  it('deletes', async () => {
    await expectRequest(http, api().delete('b'), 'DELETE', `${base}/b`)
  })

  it('gets the types to create from', async () => {
    const list = [{ id: 'a', title: 'A' }]
    const { result } = await expectRequest(http, api().options(), 'GET', `${base}/options`, list)
    expect(result).toEqual(list)
  })
})

describe('BatteriesService', () => {
  const api = () => TestBed.inject(BatteriesService)
  const base = '/api/batteries'

  it('lists and gets', async () => {
    const query = { status: 'submitted', batteryTypeId: 'bt1' }
    await expectRequest(http, api().list(), 'GET', base, {})
    await expectRequest(
      http,
      api().list(query),
      'GET',
      `${base}?status=submitted&batteryTypeId=bt1`,
      {},
    )
    await expectRequest(http, api().get('c'), 'GET', `${base}/c`, {})
  })

  it('creates with the batteryTypeId field', async () => {
    const { req } = await expectRequest(
      http,
      api().create({ batteryTypeId: 'bt', name: 'run' }),
      'POST',
      base,
      {},
    )
    expect(req.body).toEqual({ batteryTypeId: 'bt', name: 'run' })
  })

  it('deletes', async () => {
    await expectRequest(http, api().delete('c'), 'DELETE', `${base}/c`)
  })
})

describe('PublicService', () => {
  const api = () => TestBed.inject(PublicService)
  const base = '/api/tenants/org'
  const link = { tenant: 'org', token: 'tok' }
  const form = `${base}/forms/by-token/tok`
  const battery = `${base}/batteries/by-token/tok`

  it('reads the public page of one organisation', async () => {
    const page = { items: [], total: 0, page: 1, pageSize: 25 }
    const query = { page: 2, search: 'a' }
    await expectRequest(http, api().listForms('org'), 'GET', `${base}/forms`, page)
    const forms = `${base}/forms?page=2&search=a`
    await expectRequest(http, api().listForms('org', query), 'GET', forms, page)
    await expectRequest(http, api().countForms('org'), 'GET', `${base}/forms/counts`, [])
    const batteries = `${base}/batteries?page=2&search=a`
    await expectRequest(http, api().listBatteries('org', query), 'GET', batteries, page)
    await expectRequest(http, api().formTypes('org'), 'GET', `${base}/form-types/options`, [])
    await expectRequest(http, api().batteryTypes('org'), 'GET', `${base}/battery-types/options`, [])
  })

  it('reads the public rows of every organisation when none is named', async () => {
    const page = { items: [], total: 0, page: 1, pageSize: 25 }
    const all = '/api/public'
    const forms = `${all}/forms?search=a`
    await expectRequest(http, api().listForms(undefined, { search: 'a' }), 'GET', forms, page)
    await expectRequest(http, api().countForms(undefined), 'GET', `${all}/forms/counts`, [])
    await expectRequest(http, api().listBatteries(undefined), 'GET', `${all}/batteries`, page)
    await expectRequest(http, api().formTypes(undefined), 'GET', `${all}/form-types/options`, [])
    const batteryTypes = `${all}/battery-types/options`
    await expectRequest(http, api().batteryTypes(undefined), 'GET', batteryTypes, [])
  })

  it('creates on the public page', async () => {
    const a = { formTypeId: 't' }
    const b = { batteryTypeId: 't' }
    const one = await expectRequest(http, api().createForm('org', a), 'POST', `${base}/forms`, {})
    expect(one.req.body).toEqual(a)
    const url = `${base}/batteries`
    const two = await expectRequest(http, api().createBattery('org', b), 'POST', url, {})
    expect(two.req.body).toEqual(b)
  })

  it('opens and renames with a share link', async () => {
    await expectRequest(http, api().getForm(link), 'GET', form, {})
    await expectRequest(http, api().getBattery(link), 'GET', battery, {})
    const one = await expectRequest(http, api().renameForm(link, 'New'), 'PATCH', form, {})
    const two = await expectRequest(http, api().renameBattery(link, 'New'), 'PATCH', battery, {})
    expect([one.req.body, two.req.body]).toEqual([{ name: 'New' }, { name: 'New' }])
  })

  it('finds the organisation of an old link', async () => {
    const found = { tenantId: 'org' }
    const url = '/api/share-links/tok'
    const { result } = await expectRequest(http, api().findShareLink('tok'), 'GET', url, found)
    expect(result).toEqual(found)
  })

  it('reads prior answers', async () => {
    const { result } = await expectRequest(
      http,
      api().priorAnswers(link),
      'GET',
      `${form}/prior-answers`,
      { answers: { q1: 1 } },
    )
    expect(result).toEqual({ q1: 1 })
  })

  it('submits answers and metrics', async () => {
    const { req } = await expectRequest(
      http,
      api().submitAnswers(link, { q1: 'x' }, { score: 3 }),
      'PATCH',
      `${form}/submit`,
      {},
    )
    expect(req.body).toEqual({ answers: { q1: 'x' }, metrics: { score: 3 } })
  })

  it('submits empty metrics by default', async () => {
    const { req } = await expectRequest(
      http,
      api().submitAnswers(link, {}),
      'PATCH',
      `${form}/submit`,
      {},
    )
    expect(req.body).toEqual({ answers: {}, metrics: {} })
  })

  it('lists and appends the event log by token', async () => {
    const event = { seq: 0, at: 'now', command: 'CompleteForm', payload: {} } as const
    const listed = await expectRequest(http, api().listCommands(link), 'GET', `${form}/commands`, [
      event,
    ])
    expect(listed.result).toEqual([event])

    const later = await expectRequest(
      http,
      api().listCommands(link, 4),
      'GET',
      `${form}/commands?after=4`,
      [],
    )
    expect(later.result).toEqual([])

    const { req } = await expectRequest(
      http,
      api().appendCommands(link, [event]),
      'POST',
      `${form}/commands`,
    )
    expect(req.body).toEqual({ commands: [event] })
    expect(api().commandsUrl(link)).toBe(`${form}/commands`)
    expect(api().streamUrl(link)).toBe(`${form}/commands/stream`)
  })
})

describe('BrokerService', () => {
  it('reads the state of RabbitMQ', async () => {
    const state = { version: '4.4.1' }
    const call = TestBed.inject(BrokerService).get()
    const { result } = await expectRequest(http, call, 'GET', '/api/broker', state)
    expect(result).toEqual(state)
  })
})

describe('CommandLogService', () => {
  it('lists the change history with its filters', async () => {
    const page = { items: [], total: 0, page: 1, pageSize: 25 }
    const call = TestBed.inject(CommandLogService).list({ entity: 'form_type', entityId: 'f1' })
    const { result } = await expectRequest(
      http,
      call,
      'GET',
      '/api/command-log?entity=form_type&entityId=f1',
      page,
    )
    expect(result).toEqual(page)
  })
})

describe('TenantService', () => {
  const api = () => TestBed.inject(TenantService)

  it('reads and renames the tenant of the session', async () => {
    const tenant = { name: 'Acme', users: [{ id: 'u1', email: 'a@example.com' }] }
    const { result } = await expectRequest(http, api().get(), 'GET', '/api/auth/tenant', tenant)
    expect(result).toEqual(tenant)
    const { req } = await expectRequest(
      http,
      api().rename('Acme'),
      'PATCH',
      '/api/auth/tenant',
      tenant,
    )
    expect(req.body).toEqual({ name: 'Acme' })
    // Signed out meanwhile: a late answer must not bring the session back.
    expect(TestBed.inject(AuthService).user()).toBeNull()
  })
})

describe('AuthService', () => {
  const api = () => TestBed.inject(AuthService)
  const base = '/api/auth'
  const user = { id: 'u1', email: 'a@example.com' }
  const credentials = { email: 'a@example.com', password: 'twelve chars!' }

  it('loads the signed-in user with a new access token', async () => {
    const { req, result } = await expectRequest(http, api().load(), 'POST', `${base}/token`, {
      user,
      expiresAt: '2026-01-01T00:05:00Z',
    })
    expect(req.body).toBeNull()
    expect(result).toEqual(user)
    expect(api().user()).toEqual(user)
  })

  it('treats any failed renewal at startup as signed out', async () => {
    for (const status of [401, 502]) {
      const result = firstValueFrom(api().load())
      http.expectOne(`${base}/token`).flush(null, { status, statusText: 'Failed' })
      expect(await result).toBeNull()
      expect(api().user()).toBeNull()
    }
  })

  it('logs in with the cookie, then gets a token', async () => {
    const result = firstValueFrom(api().login(credentials))
    const login = http.expectOne({ method: 'POST', url: `${base}/login?useCookies=true` })
    expect(login.request.body).toEqual(credentials)
    login.flush(null)
    http.expectOne(`${base}/token`).flush({ user })
    expect(await result).toEqual(user)
    expect(api().user()).toEqual(user)
  })

  it.each([
    ['Failed', 'Wrong email or password.'],
    ['LockedOut', 'Too many failed attempts. Try again in 15 minutes.'],
    ['Too many attempts. Try again in a minute.', 'Too many attempts. Try again in a minute.'],
  ])('turns the login detail %s into a message', async (detail, message) => {
    const result = firstValueFrom(api().login(credentials))
    http
      .expectOne(`${base}/login?useCookies=true`)
      .flush({ detail }, { status: 401, statusText: 'Unauthorized' })
    await expect(result).rejects.toThrow(message)
    expect(api().user()).toBeNull()
  })

  it('registers', async () => {
    const { req } = await expectRequest(
      http,
      api().register(credentials),
      'POST',
      `${base}/register`,
    )
    expect(req.body).toEqual(credentials)
  })

  it('logs out and forgets the user, even when the session had already ended', async () => {
    await expectRequest(http, api().load(), 'POST', `${base}/token`, { user })
    await expectRequest(http, api().logout(), 'POST', `${base}/logout`)
    expect(api().user()).toBeNull()

    await expectRequest(http, api().load(), 'POST', `${base}/token`, { user })
    const result = firstValueFrom(api().logout(), { defaultValue: undefined })
    http.expectOne(`${base}/logout`).flush(null, { status: 401, statusText: 'Unauthorized' })
    await result
    expect(api().user()).toBeNull()
  })

  describe('renewal', () => {
    const minutes = (n: number) => n * 60_000
    let hidden = false
    beforeEach(() => {
      vi.useFakeTimers({ now: new Date('2026-01-01T00:00:00Z') })
      hidden = false
      vi.spyOn(document, 'visibilityState', 'get').mockImplementation(() =>
        hidden ? 'hidden' : 'visible',
      )
    })
    afterEach(() => vi.useRealTimers())

    const signIn = async () => {
      const loaded = firstValueFrom(api().load())
      http.expectOne(`${base}/token`).flush({ user, expiresAt: '2026-01-01T00:05:00Z' })
      await loaded
    }

    it('renews a minute before the token expires', async () => {
      await signIn()
      vi.advanceTimersByTime(minutes(4) - 1)
      http.expectNone(`${base}/token`)
      vi.advanceTimersByTime(1)
      http.expectOne(`${base}/token`).flush({ user, expiresAt: '2026-01-01T00:09:00Z' })
      vi.advanceTimersByTime(minutes(4) - 1)
      http.expectNone(`${base}/token`)
      vi.advanceTimersByTime(1)
      http.expectOne(`${base}/token`).flush({ user, expiresAt: '2026-01-01T00:13:00Z' })
    })

    it('waits while the page is hidden, and renews when it is shown', async () => {
      await signIn()
      hidden = true
      vi.advanceTimersByTime(minutes(10))
      http.expectNone(`${base}/token`)
      hidden = false
      document.dispatchEvent(new Event('visibilitychange'))
      http.expectOne(`${base}/token`).flush({ user, expiresAt: '2026-01-01T00:15:00Z' })
      expect(api().user()).toEqual(user)
    })

    it('does not renew when the page is shown with a fresh token', async () => {
      await signIn()
      document.dispatchEvent(new Event('visibilitychange'))
      http.expectNone(`${base}/token`)
    })

    it('shares one request between calls made while it runs', async () => {
      await signIn()
      const results = Array.from({ length: 3 }, () => firstValueFrom(api().renew()))
      http.expectOne(`${base}/token`).flush({ user, expiresAt: '2026-01-01T00:05:00Z' })
      expect(await Promise.all(results)).toEqual([user, user, user])
      api().renew().subscribe()
      http.expectOne(`${base}/token`).flush({ user, expiresAt: '2026-01-01T00:05:00Z' })
    })

    it('ends the session on a 401 and stops renewing', async () => {
      await signIn()
      const result = firstValueFrom(api().renew())
      http.expectOne(`${base}/token`).flush(null, { status: 401, statusText: 'Unauthorized' })
      expect(await result).toBeNull()
      expect(api().user()).toBeNull()
      vi.advanceTimersByTime(minutes(10))
      http.expectNone(`${base}/token`)
    })

    it('keeps the session when the auth side does not answer, and tries again in 30 s', async () => {
      await signIn()
      const result = firstValueFrom(api().renew())
      http.expectOne(`${base}/token`).flush(null, { status: 502, statusText: 'Bad Gateway' })
      await expect(result).rejects.toThrow(/502/)
      expect(api().user()).toEqual(user)
      vi.advanceTimersByTime(30_000)
      http.expectOne(`${base}/token`).flush({ user, expiresAt: '2026-01-01T00:05:30Z' })
    })
  })

  it('asks for a reset code', async () => {
    const { req } = await expectRequest(
      http,
      api().forgotPassword('a@example.com'),
      'POST',
      `${base}/forgotPassword`,
    )
    expect(req.body).toEqual({ email: 'a@example.com' })
  })

  it('resets the password, and words a bad code for people', async () => {
    const request = { email: 'a@example.com', resetCode: 'C0DE', newPassword: 'twelve chars!' }
    const { req } = await expectRequest(
      http,
      api().resetPassword(request),
      'POST',
      `${base}/resetPassword`,
    )
    expect(req.body).toEqual(request)

    const bad = firstValueFrom(api().resetPassword(request))
    http
      .expectOne(`${base}/resetPassword`)
      .flush(
        { errors: { invalidToken: ['Invalid token.'] } },
        { status: 400, statusText: 'Bad Request' },
      )
    await expect(bad).rejects.toThrow('That code is wrong or has expired.')
  })

  it('reads the account', async () => {
    const info = { email: 'a@example.com', isEmailConfirmed: false }
    const { result } = await expectRequest(
      http,
      api().account(),
      'GET',
      `${base}/manage/info`,
      info,
    )
    expect(result).toEqual(info)
  })

  it('changes the password, and words a wrong current password for people', async () => {
    const { req } = await expectRequest(
      http,
      api().changePassword('old one', 'a new passphrase'),
      'POST',
      `${base}/manage/info`,
      { email: 'a@example.com', isEmailConfirmed: true },
    )
    expect(req.body).toEqual({ oldPassword: 'old one', newPassword: 'a new passphrase' })

    const wrong = firstValueFrom(api().changePassword('bad', 'a new passphrase'))
    http
      .expectOne(`${base}/manage/info`)
      .flush(
        { errors: { passwordMismatch: ['Incorrect password.'] } },
        { status: 400, statusText: 'Bad Request' },
      )
    await expect(wrong).rejects.toThrow('Your current password is wrong.')

    const other = firstValueFrom(api().changePassword('old one', 'short'))
    http
      .expectOne(`${base}/manage/info`)
      .flush(
        { errors: { passwordTooShort: ['Passwords must be at least 12 characters.'] } },
        { status: 400, statusText: 'Bad Request' },
      )
    await expect(other).rejects.toThrow('Passwords must be at least 12 characters.')
  })

  it('resends the confirmation email', async () => {
    const { req } = await expectRequest(
      http,
      api().resendConfirmation('a@example.com'),
      'POST',
      `${base}/resendConfirmationEmail`,
    )
    expect(req.body).toEqual({ email: 'a@example.com' })
  })

  it('reads whether registration is on, and treats a failure as off', async () => {
    const on = await expectRequest(http, api().allowsRegistration(), 'GET', `${base}/config`, {
      allowRegistration: true,
    })
    expect(on.result).toBe(true)

    const off = firstValueFrom(api().allowsRegistration())
    http.expectOne(`${base}/config`).flush(null, { status: 500, statusText: 'Error' })
    expect(await off).toBe(false)
  })
})
