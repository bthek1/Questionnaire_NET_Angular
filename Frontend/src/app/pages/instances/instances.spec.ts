import { BatteryInstancesPage } from './batteries.page'
import { FormInstancesPage } from './forms.page'
import { renderPage } from '@/testing/page'

const at = '2026-01-02T00:00:00Z'

function rows(root: HTMLElement) {
  return [...root.querySelectorAll('tbody tr')].map((row) =>
    [...row.querySelectorAll('td')].slice(0, 4).map((td) => td.textContent?.trim()),
  )
}

describe('FormInstancesPage', () => {
  const url = '/public/form-instances'
  const form = {
    id: 'f1',
    formTypeTitle: 'Mood Check',
    name: 'Spring',
    startedAt: null,
    submittedAt: null,
    isPublic: false,
    createdAt: at,
  }

  it('shows complete and incomplete forms with their status', async () => {
    const { fixture, respond } = await renderPage(FormInstancesPage)
    expect(fixture.nativeElement.querySelector('app-skeleton')).not.toBeNull()
    await respond('GET', url, [
      form,
      { ...form, id: 'f2', name: '', startedAt: at },
      { ...form, id: 'f3', startedAt: at, submittedAt: at },
    ])
    expect(rows(fixture.nativeElement).map((r) => r.slice(0, 3))).toEqual([
      ['Mood Check', 'Spring', 'Pending'],
      ['Mood Check', '—', 'In progress'],
      ['Mood Check', 'Spring', 'Submitted'],
    ])
  })

  it('links only public forms, to their preview', async () => {
    const { fixture, respond } = await renderPage(FormInstancesPage)
    await respond('GET', url, [form, { ...form, id: 'f2', isPublic: true }])
    const links = [...(fixture.nativeElement as HTMLElement).querySelectorAll('tbody a')]
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/browse/f2'])
  })

  it('says when there are none', async () => {
    const { respond, text } = await renderPage(FormInstancesPage)
    await respond('GET', url, [])
    expect(text()).toContain('No forms deployed yet.')
  })

  it('offers a retry after a failure', async () => {
    const { respond, text, button, settle } = await renderPage(FormInstancesPage)
    await respond('GET', url, 500)
    expect(text()).toContain('Could not load the forms.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', url, [form])
    expect(text()).toContain('Mood Check')
  })
})

describe('BatteryInstancesPage', () => {
  const url = '/public/battery-instances'
  const todo = { formTypeTitle: 'Mood Check', startedAt: null, submittedAt: null }
  const done = { ...todo, startedAt: at, submittedAt: at }
  const battery = {
    id: 'b1',
    batteryTypeTitle: 'Intake',
    name: 'Cohort',
    forms: [todo, todo],
    isComplete: false,
    createdAt: at,
  }

  it('shows complete and incomplete batteries with their progress', async () => {
    const { fixture, respond } = await renderPage(BatteryInstancesPage)
    expect(fixture.nativeElement.querySelector('app-skeleton')).not.toBeNull()
    await respond('GET', url, [
      battery,
      { ...battery, id: 'b2', name: '', forms: [done, todo] },
      { ...battery, id: 'b3', forms: [done, done], isComplete: true },
    ])
    expect(rows(fixture.nativeElement)).toEqual([
      ['Cohort', 'Intake', 'Pending', '0 of 2'],
      ['—', 'Intake', 'In progress', '1 of 2'],
      ['Cohort', 'Intake', 'Complete', '2 of 2'],
    ])
    expect(fixture.nativeElement.querySelector('tbody a')).toBeNull()
  })

  it('says when there are none', async () => {
    const { respond, text } = await renderPage(BatteryInstancesPage)
    await respond('GET', url, [])
    expect(text()).toContain('No batteries deployed yet.')
  })

  it('offers a retry after a failure', async () => {
    const { respond, text, button, settle } = await renderPage(BatteryInstancesPage)
    await respond('GET', url, 500)
    expect(text()).toContain('Could not load the batteries.')
    button('Try again')[0].click()
    await settle()
    await respond('GET', url, [battery])
    expect(text()).toContain('Intake')
  })
})
