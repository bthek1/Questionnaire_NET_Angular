import { TestBed } from '@angular/core/testing'
import { BatteryInstancesPage } from './batteries.page'
import { FormInstancesPage } from './forms.page'
import { NewInstancePage } from './new.page'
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

describe('FormInstancesPage', () => {
  const url = '/forms'
  const form = {
    id: 'f1',
    formType: { title: 'Mood Check' },
    name: 'Spring',
    startedAt: null,
    submittedAt: null,
    isPublic: false,
    createdAt: at,
  }

  it('shows complete and incomplete forms with their status', async () => {
    const { fixture, respond } = await renderPage(FormInstancesPage)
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

  it('links only public forms, to their preview', async () => {
    const { fixture, respond } = await renderPage(FormInstancesPage)
    await respond('GET', url, paged([form, { ...form, id: 'f2', isPublic: true }]))
    const links = [...(fixture.nativeElement as HTMLElement).querySelectorAll('tbody a')]
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/browse/f2'])
  })

  it('says when there are none', async () => {
    const { respond, text } = await renderPage(FormInstancesPage)
    await respond('GET', url, paged([]))
    expect(text()).toContain('No forms yet.')
  })

  it('offers a retry after a failure', async () => {
    const { respond, text, button, settle } = await renderPage(FormInstancesPage)
    await respond('GET', url, 500)
    expect(text()).toContain('Could not load the forms.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', url, paged([form]))
    expect(text()).toContain('Mood Check')
  })
})

describe('BatteryInstancesPage', () => {
  const url = '/batteries'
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
    const { fixture, respond } = await renderPage(BatteryInstancesPage)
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

  it('says when there are none', async () => {
    const { respond, text } = await renderPage(BatteryInstancesPage)
    await respond('GET', url, paged([]))
    expect(text()).toContain('No batteries yet.')
  })

  it('offers a retry after a failure', async () => {
    const { respond, text, button, settle } = await renderPage(BatteryInstancesPage)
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
    page: FormInstancesPage,
    url: '/forms',
    take: '/take/tok',
    row: { formType: { title: 'Mood' }, startedAt: at, submittedAt: null },
    done: { submittedAt: at },
  },
  {
    kind: 'battery' as const,
    page: BatteryInstancesPage,
    url: '/batteries',
    take: '/take-battery/tok',
    row: { batteryTypeName: 'Intake', forms: [], isComplete: false },
    done: { isComplete: true },
  },
])('a $kind created in this browser', ({ kind, page, url, take, row, done }) => {
  const mine = { ...row, id: 'mine', name: 'Old', createdAt: at }
  const open = async (list: object[]) => {
    localStorage.setItem('createdInstances', JSON.stringify({ mine: 'tok' }))
    const rendered = await renderPage<unknown>(page)
    await rendered.respond('GET', url, paged(list))
    return rendered
  }

  it('can be opened and renamed; the others, and submitted ones, cannot', async () => {
    const { button } = await open([mine, { ...mine, id: 'theirs' }])
    expect(button('Open').map((a) => a.getAttribute('href'))).toEqual([take])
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
      { kind },
    )
    const field = kind === 'form' ? 'formTypeId' : 'batteryTypeId'
    await respond('GET', kind === 'form' ? '/form-types/options' : '/battery-types/options', [
      { id: 't1', title: 'Mood' },
    ])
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
    expect(navigate).toHaveBeenCalledWith([`/instances${url}`])
  })
})

describe('NewInstancePage', () => {
  it('says when there are no types, and offers a retry after a failure', async () => {
    const { respond, text, button, settle } = await renderPage(NewInstancePage, { kind: 'form' })
    await respond('GET', '/form-types/options', 500)
    expect(text()).toContain('Could not load the types.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', '/form-types/options', [])
    expect(text()).toContain('There are no form types to choose from yet.')
  })
})
