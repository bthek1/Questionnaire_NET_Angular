import { TestBed } from '@angular/core/testing'
import { NewInstancePage } from './new.page'
import { BatteriesListPage } from '@/pages/batteries/list.page'
import { FormsListPage } from '@/pages/forms/list.page'
import { CreatedInstances } from '@/lib/created-instances'
import { paged } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const at = '2026-01-02T00:00:00Z'

function rows(root: HTMLElement) {
  return [...root.querySelectorAll('tbody tr')].map((row) =>
    [...row.querySelectorAll('td')].slice(0, 4).map((td) => td.textContent?.trim()),
  )
}

beforeEach(() => localStorage.removeItem('createdInstances'))

function type(root: HTMLElement, selector: string, value: string) {
  const field = root.querySelector<HTMLInputElement | HTMLSelectElement>(selector)!
  field.value = value
  field.dispatchEvent(new Event('input'))
  field.dispatchEvent(new Event('change'))
}

const counts = [{ formTypeId: 't1', title: 'Mood Check', count: 3 }]

async function visitorForms(queryParams: Record<string, string> = {}) {
  const page = await renderPage(FormsListPage, { tenant: 'org' }, [], false, queryParams)
  await page.respond('GET', '/tenants/org/forms/counts', counts)
  return page
}

describe('FormsListPage for a visitor', () => {
  const url = '/tenants/org/forms'
  const form = {
    id: 'f1',
    tenantId: 'org',
    formType: { title: 'Mood Check' },
    name: 'Spring',
    shareToken: 'open-token',
    startedAt: null,
    submittedAt: null,
    createdAt: at,
  }

  it('shows complete and incomplete forms with their status', async () => {
    const { fixture, respond } = await visitorForms()
    expect(fixture.nativeElement.querySelector('app-skeleton')).not.toBeNull()
    await respond(
      'GET',
      url,
      paged([
        form,
        { ...form, id: 'f2', name: '', startedAt: at },
        { ...form, id: 'f3', startedAt: at, submittedAt: at },
      ]),
    )
    expect(rows(fixture.nativeElement).map((r) => r.slice(0, 3))).toEqual([
      ['Mood Check', 'Spring', 'Pending'],
      ['Mood Check', '—', 'In progress'],
      ['Mood Check', 'Spring', 'Submitted'],
    ])
  })

  it('opens every form that is not submitted, and nothing else', async () => {
    const { fixture, respond } = await visitorForms()
    await respond('GET', url, paged([form, { ...form, id: 'f2', submittedAt: at }]))
    const links = [...(fixture.nativeElement as HTMLElement).querySelectorAll('tbody a')]
    // The type title and the Open button.
    expect(links.map((a) => a.getAttribute('href'))).toEqual([
      '/o/org/take/open-token',
      '/o/org/take/open-token',
    ])
  })

  it('has the same type list and columns as for an owner, without the owner actions', async () => {
    const { fixture, respond, http } = await visitorForms()
    await respond('GET', url, paged([form]))
    const root = fixture.nativeElement as HTMLElement
    expect(root.querySelector('aside')!.textContent).toMatch(/All types\s*Mood Check\s*3/)
    const headers = [...root.querySelectorAll('th')].map((th) => th.textContent!.trim())
    expect(headers).toEqual(['Type', 'Name', 'Status', 'Created', 'Actions'])
    expect(root.querySelector('tbody button, app-copy-button')).toBeNull()
    http.verify()
  })

  it('is the same for a signed-in user, also of that organisation', async () => {
    const { fixture, respond, button } = await renderPage(
      FormsListPage,
      { tenant: 'org' },
      [],
      true,
    )
    await respond('GET', '/tenants/org/forms/counts', counts)
    await respond('GET', url, paged([form]))
    expect(button('Open')).toHaveLength(1)
    expect(button('+ New Form')[0].getAttribute('href')).toBe('/o/org/forms/new')
    expect(fixture.nativeElement.querySelector('tbody button, app-copy-button')).toBeNull()
  })

  it('shows the id of the organisation and links to its batteries', async () => {
    const { fixture, button } = await visitorForms()
    const id = fixture.nativeElement.querySelector('[data-testid=public-tenant]')
    expect(id.textContent).toBe('org')
    expect(button('See the public batteries')[0].getAttribute('href')).toBe('/o/org/batteries')
  })

  it('shows only the reason for a link to an unknown organisation', async () => {
    const { respond, fixture, text } = await visitorForms()
    await respond('GET', url, 404)
    expect(fixture.nativeElement.querySelector('app-public-intro').textContent.trim()).toBe(
      'Organisation not found.',
    )
    expect(text()).not.toContain('+ New Form')
    expect(fixture.nativeElement.querySelector('app-list-controls')).toBeNull()
    expect(text()).not.toContain('Could not load the forms.')
  })

  it('can leave the type filter of a shared link', async () => {
    const type = '0b0e0000-0000-7000-8000-000000000001'
    const { respond, button, settle, fixture } = await visitorForms({ type })
    await respond('GET', `${url}?formTypeId=${type}`, paged([form]))
    expect(rows(fixture.nativeElement)[0][0]).toBe('Spring')
    button('All types')[0].click()
    await settle()
    await respond('GET', url, paged([form]))
    expect(rows(fixture.nativeElement)[0][0]).toBe('Mood Check')
  })

  it('says when there are none', async () => {
    const { respond, text } = await visitorForms()
    await respond('GET', url, paged([]))
    expect(text()).toContain('No forms yet.')
  })

  it('offers a retry after a failure', async () => {
    const { respond, text, button, settle } = await visitorForms()
    await respond('GET', url, 500)
    expect(text()).toContain('Could not load the forms.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', url, paged([form]))
    expect(text()).toContain('Mood Check')
  })
})

describe('BatteriesListPage for a visitor', () => {
  const url = '/tenants/org/batteries'
  const todo = { formTypeName: 'Mood Check', startedAt: null, submittedAt: null }
  const done = { ...todo, startedAt: at, submittedAt: at }
  const battery = {
    id: 'b1',
    batteryTypeName: 'Intake',
    name: 'Cohort',
    forms: [todo, todo],
    isComplete: false,
    createdAt: at,
  }

  it('shows complete and incomplete batteries with their progress', async () => {
    const { fixture, respond } = await renderPage(BatteriesListPage, { tenant: 'org' })
    expect(fixture.nativeElement.querySelector('app-skeleton')).not.toBeNull()
    await respond(
      'GET',
      url,
      paged([
        battery,
        { ...battery, id: 'b2', name: '', forms: [done, todo] },
        { ...battery, id: 'b3', forms: [done, done], isComplete: true },
      ]),
    )
    expect(rows(fixture.nativeElement)).toEqual([
      ['Cohort', 'Intake', 'Pending', '0 of 2'],
      ['—', 'Intake', 'In progress', '1 of 2'],
      ['Cohort', 'Intake', 'Complete', '2 of 2'],
    ])
    expect(fixture.nativeElement.querySelector('tbody a')).toBeNull()
  })

  it('shows only the reason for a link to an unknown organisation', async () => {
    const { respond, fixture, text } = await renderPage(BatteriesListPage, { tenant: 'org' })
    await respond('GET', url, 404)
    expect(fixture.nativeElement.querySelector('app-public-intro').textContent.trim()).toBe(
      'Organisation not found.',
    )
    expect(text()).not.toContain('+ New Battery')
    expect(fixture.nativeElement.querySelector('app-list-controls')).toBeNull()
    expect(text()).not.toContain('Could not load the batteries.')
  })

  it('says when there are none', async () => {
    const { respond, text } = await renderPage(BatteriesListPage, { tenant: 'org' })
    await respond('GET', url, paged([]))
    expect(text()).toContain('No batteries yet.')
  })

  it('offers a retry after a failure', async () => {
    const { respond, text, button, settle } = await renderPage(BatteriesListPage, { tenant: 'org' })
    await respond('GET', url, 500)
    expect(text()).toContain('Could not load the batteries.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', url, paged([battery]))
    expect(text()).toContain('Intake')
  })
})

describe.each([
  {
    kind: 'form' as const,
    page: FormsListPage,
    url: '/tenants/org/forms',
    list: '/o/org/forms',
    take: '/o/org/take/tok',
    row: { formType: { title: 'Mood' }, shareToken: 'tok', startedAt: at, submittedAt: null },
    done: { submittedAt: at },
  },
  {
    kind: 'battery' as const,
    page: BatteriesListPage,
    url: '/tenants/org/batteries',
    list: '/o/org/batteries',
    take: '/o/org/take-battery/tok',
    row: { batteryTypeName: 'Intake', forms: [], isComplete: false },
    done: { isComplete: true },
  },
])('a $kind created in this browser', ({ kind, page, url, list: listUrl, take, row, done }) => {
  const mine = { ...row, id: 'mine', tenantId: 'org', name: 'Old', createdAt: at }
  const open = async (list: object[]) => {
    localStorage.setItem('createdInstances', JSON.stringify({ mine: 'tok' }))
    const rendered = await renderPage<unknown>(page, { tenant: 'org' })
    if (kind === 'form') await rendered.respond('GET', '/tenants/org/forms/counts', counts)
    await rendered.respond('GET', url, paged(list))
    return rendered
  }

  it('can be renamed, which the others and submitted ones cannot', async () => {
    const { button } = await open([mine, { ...mine, id: 'theirs' }])
    // Every open form can be opened, but a battery only by whoever created it.
    const links = kind === 'form' ? [take, take] : [take]
    expect(button('Open').map((a) => a.getAttribute('href'))).toEqual(links)
    expect(button('Rename')).toHaveLength(1)
    TestBed.resetTestingModule()
    const finished = await open([{ ...mine, ...done }])
    expect(() => finished.button('Open')).toThrow()
    expect(() => finished.button('Rename')).toThrow()
    expect(() => finished.button('Delete')).toThrow()
  })

  it('is renamed in a dialog, which stays open with the reason after a failure', async () => {
    const { fixture, respond, button, settle } = await open([mine])
    const root = fixture.nativeElement as HTMLElement
    button('Rename')[0].click()
    await settle()
    expect(root.querySelector<HTMLInputElement>('#rename')!.value).toBe('Old')
    type(root, '#rename', ' New ')
    button('Save')[0].click()
    await settle()
    await respond('PATCH', `${url}/by-token/tok`, 409)
    expect(root.querySelector('[role=dialog] [role=alert]')!.textContent).toBe('error')

    button('Save')[0].click()
    await settle()
    const req = await respond('PATCH', `${url}/by-token/tok`, {})
    expect(req.body).toEqual({ name: 'New' })
    await respond('GET', url, paged([{ ...mine, name: 'New' }]))
    expect(root.querySelector('[role=dialog]')).toBeNull()
    expect(root.querySelector('tbody')!.textContent).toContain('New')
  })

  it('closes the dialog on Cancel without a request', async () => {
    const { fixture, button, settle, http } = await open([mine])
    button('Rename')[0].click()
    await settle()
    button('Cancel')[0].click()
    await settle()
    expect(fixture.nativeElement.querySelector('[role=dialog]')).toBeNull()
    http.verify()
  })

  it('is created on the new page, which keeps its token', async () => {
    const { fixture, respond, button, settle, text, navigate, http } = await renderPage(
      NewInstancePage,
      { tenant: 'org', kind },
    )
    const field = kind === 'form' ? 'formTypeId' : 'batteryTypeId'
    await respond('GET', `/tenants/org/${kind}-types/options`, [
      { id: 't1', title: 'Mood', tenantId: 'org' },
    ])
    expect(text()).toContain('Each change you make in a form is recorded')
    button('Create')[0].click()
    await settle()
    expect(text()).toContain('Please select a type.')
    http.expectNone({ method: 'POST' })

    type(fixture.nativeElement, '#type', 't1')
    type(fixture.nativeElement, '#name', ' Spring ')
    button('Create')[0].click()
    await settle()
    await respond('POST', url, 429)
    expect(fixture.nativeElement.querySelector('[role=alert]').textContent).toBe('error')
    expect(navigate).not.toHaveBeenCalled()

    button('Create')[0].click()
    await settle()
    const req = await respond('POST', url, { id: 'mine', shareToken: 'tok' })
    expect(req.body).toEqual({ [field]: 't1', name: 'Spring' })
    expect(TestBed.inject(CreatedInstances).token('mine')).toBe('tok')
    expect(navigate).toHaveBeenCalledWith([listUrl])
  })
})

describe('NewInstancePage', () => {
  it('says when there are no types, and offers a retry after a failure', async () => {
    const { respond, text, button, settle } = await renderPage(NewInstancePage, {
      tenant: 'org',
      kind: 'form',
    })
    await respond('GET', '/tenants/org/form-types/options', 500)
    expect(text()).toContain('Could not load the types.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', '/tenants/org/form-types/options', [])
    expect(text()).toContain('There are no form types to choose from yet.')
  })
})

describe('a visitor without a link to an organisation', () => {
  it('gets the forms of every organisation, each with the links of its own', async () => {
    const { fixture, respond, button, text } = await renderPage(FormsListPage)
    await respond('GET', '/public/forms/counts', counts)
    const form = { formType: { title: 'Mood' }, name: '', submittedAt: null, createdAt: at }
    await respond(
      'GET',
      '/public/forms',
      paged([
        { ...form, id: 'f1', tenantId: 'org1', shareToken: 't1' },
        { ...form, id: 'f2', tenantId: 'org2', shareToken: 't2' },
      ]),
    )
    expect(button('Open').map((a) => a.getAttribute('href'))).toEqual([
      '/o/org1/take/t1',
      '/o/org2/take/t2',
    ])
    expect(button('+ New Form')[0].getAttribute('href')).toBe('/forms/new')
    expect(button('See the public batteries')[0].getAttribute('href')).toBe('/batteries')
    expect(text()).not.toContain('organisation')
    expect(fixture.nativeElement.querySelector('tbody button, app-copy-button')).toBeNull()
  })

  it('gets the batteries of every organisation', async () => {
    localStorage.setItem('createdInstances', JSON.stringify({ b1: 'tok' }))
    const { respond, button } = await renderPage(BatteriesListPage)
    const battery = { batteryTypeName: 'Intake', name: '', forms: [], createdAt: at }
    await respond('GET', '/public/batteries', paged([{ ...battery, id: 'b1', tenantId: 'org2' }]))
    expect(button('Open')[0].getAttribute('href')).toBe('/o/org2/take-battery/tok')
    expect(button('+ New Battery')[0].getAttribute('href')).toBe('/batteries/new')
  })

  it('creates a form in the organisation of its type', async () => {
    const { fixture, respond, button, settle, navigate } = await renderPage(NewInstancePage, {
      kind: 'form',
    })
    await respond('GET', '/public/form-types/options', [
      { id: 't1', title: 'Mood', tenantId: 'org1' },
      { id: 't2', title: 'Sleep', tenantId: 'org2' },
    ])
    type(fixture.nativeElement, '#type', 't2')
    button('Create')[0].click()
    await settle()
    const created = { id: 'f1', shareToken: 'tok' }
    const req = await respond('POST', '/tenants/org2/forms', created)
    expect(req.body).toEqual({ formTypeId: 't2', name: undefined })
    expect(navigate).toHaveBeenCalledWith(['/forms'])
  })
})
