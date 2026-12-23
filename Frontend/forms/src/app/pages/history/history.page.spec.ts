import { HistoryPage } from './history.page'
import { makeEntry, paged } from '@/testing/fixtures'
import { renderPage } from '@/testing/page'

const tenant = {
  name: 'Acme',
  users: [
    { id: 'u1', email: 'ada@example.com' },
    { id: 'u2', email: 'ben@example.com' },
  ],
}

const ID = '0b0e0000-0000-7000-8000-000000000001'

async function open(queryParams: Record<string, string> = {}) {
  const page = await renderPage(HistoryPage, {}, [], false, queryParams)
  const el = page.fixture.nativeElement as HTMLElement
  const select = (label: string) =>
    el.querySelector(`select[aria-label=${label}]`) as HTMLSelectElement
  const choose = async (label: string, value: string) => {
    select(label).value = value
    select(label).dispatchEvent(new Event('change'))
    await page.settle()
  }
  const rows = () => [...el.querySelectorAll('[data-testid=history-entry]')]
  const batches = () => [...el.querySelectorAll('[data-testid=history-batch]')]
  return { ...page, el, select, choose, rows, batches }
}

describe('HistoryPage', () => {
  it('shows each change with who made it, what changed and a link to the row', async () => {
    const { respond, rows, el } = await open()
    await respond('GET', '/auth/tenant', tenant)
    await respond(
      'GET',
      '/command-log',
      paged([
        makeEntry({
          id: 'c2',
          userId: 'u2',
          changes: {
            title: { from: 'Old', to: 'Intake' },
            isPublic: { from: 'true', to: 'false' },
          },
        }),
        makeEntry({ id: 'c1', action: 'created', label: 'Old', changes: { title: { to: 'Old' } } }),
      ]),
    )

    expect(rows()).toHaveLength(2)
    const [first, second] = rows()
    expect(first.textContent).toContain('Changed form type')
    expect(first.querySelector('[data-testid=history-user]')!.textContent).toContain(
      'ben@example.com',
    )
    expect(
      [...first.querySelectorAll('[data-testid=history-change]')].map((d) =>
        d.textContent?.replace(/\s+/g, ' ').trim(),
      ),
    ).toEqual(['Old → Intake', 'Public → Private'])
    expect(first.querySelector('a')!.getAttribute('href')).toBe('/form-types/t1/json')
    expect(second.textContent).toContain('Created form type')
    expect(second.textContent).toContain('ada@example.com')
    expect(el.querySelector('time')!.getAttribute('datetime')).toBe('2026-12-20T08:00:00Z')
  })

  it('names a user who left as a former user, and a deleted row without a link', async () => {
    const { respond, rows } = await open()
    await respond('GET', '/auth/tenant', tenant)
    await respond(
      'GET',
      '/command-log',
      paged([makeEntry({ userId: 'gone', action: 'deleted', label: 'Old type', exists: false })]),
    )
    const [row] = rows()
    expect(row.textContent).toContain('by a former user')
    expect(row.textContent?.replace(/\s+/g, ' ')).toContain('Deleted form type Old type')
    expect(row.querySelector('a')).toBeNull()
  })

  it('shows "..." until the users load, and "an unknown user" when they cannot', async () => {
    const { respond, rows } = await open()
    await respond('GET', '/command-log', paged([makeEntry()]))
    expect(rows()[0].textContent).toContain('by ...')
    await respond('GET', '/auth/tenant', 500)
    expect(rows()[0].textContent).toContain('by an unknown user')
  })

  it('offers the users of the organisation and the kinds as filters', async () => {
    const { respond, choose, select, settle } = await open()
    await respond('GET', '/auth/tenant', tenant)
    await respond('GET', '/command-log', paged([]))
    expect([...select('User').options].map((o) => o.textContent?.trim())).toEqual([
      'Anyone',
      'ada@example.com',
      'ben@example.com',
    ])
    await choose('Kind', 'battery_type')
    await respond('GET', '/command-log?entity=battery_type', paged([]))
    await choose('User', 'u2')
    await respond('GET', '/command-log?entity=battery_type&userId=u2', paged([]))
    await choose('Kind', '')
    await settle()
    await respond('GET', '/command-log?userId=u2', paged([]))
  })

  it('shows the history of one row from a link, with a way back to all', async () => {
    const { respond, button, el, settle } = await open({ entity: 'form_type', entityId: ID })
    await respond('GET', '/auth/tenant', tenant)
    await respond('GET', `/command-log?entity=form_type&entityId=${ID}`, paged([makeEntry()]))
    expect(el.querySelector('[data-testid=history-one-row]')).not.toBeNull()
    button('Show all')[0].click()
    await settle()
    await respond('GET', '/command-log?entity=form_type', paged([makeEntry()]))
    expect(el.querySelector('[data-testid=history-one-row]')).toBeNull()
  })

  it('has an empty state, a no-match state and an error state', async () => {
    const { respond, text, choose } = await open()
    await respond('GET', '/auth/tenant', tenant)
    await respond('GET', '/command-log', paged([]))
    expect(text()).toContain('No changes yet.')
    await choose('Kind', 'form')
    await respond('GET', '/command-log?entity=form', paged([]))
    expect(text()).toContain('Nothing matches these filters.')
    await choose('Kind', 'battery')
    await respond('GET', '/command-log?entity=battery', 500)
    expect(text()).toContain('Could not load the change history.')
  })

  it('shows visitor rows with the browser code, and drops the user filter', async () => {
    const { respond, choose, select, rows, text } = await open({ userId: ID })
    await respond('GET', '/auth/tenant', tenant)
    await respond('GET', `/command-log?userId=${ID}`, paged([]))
    expect([...select('Who').options].map((o) => o.textContent?.trim())).toEqual([
      'Your organisation',
      'Visitors',
      'Respondents',
    ])
    await choose('Who', 'visitor')
    await respond(
      'GET',
      '/command-log?kind=visitor',
      paged([
        makeEntry({
          command: 'SubmitForm',
          entity: 'form',
          entityId: 'f1',
          userId: null,
          visitor: 'ab12cd34',
          label: 'Ada',
          changes: { answers: {}, metrics: {} },
        }),
        makeEntry({ id: 'c0', command: 'CreateForm', entity: 'form', userId: null, visitor: null }),
      ]),
    )
    expect(text()).toContain('What visitors created, renamed and submitted')
    expect(select('User')).toBeNull()
    const [submit, create] = rows()
    expect(submit.textContent?.replace(/\s+/g, ' ')).toContain('Submitted form Ada')
    expect(submit.querySelector('[data-testid=history-user]')!.textContent).toContain(
      'by visitor ab12cd34',
    )
    expect(
      [...submit.querySelectorAll('[data-testid=history-change]')].map((d) =>
        d.textContent?.trim(),
      ),
    ).toEqual(['changed', 'changed'])
    expect(create.textContent).toContain('by a visitor')
  })

  it('shows respondent rows as counted steps with a link to the replay', async () => {
    const { respond, choose, batches, rows } = await open()
    await respond('GET', '/auth/tenant', tenant)
    await respond('GET', '/command-log', paged([]))
    await choose('Who', 'respondent')
    const step = (id: string, command: string, at = '2026-12-20T08:00:00Z', exists = true) =>
      makeEntry({
        id,
        command,
        at,
        exists,
        entity: 'form',
        entityId: 'f1',
        action: 'recorded',
        userId: null,
        visitor: 'ab12cd34',
        label: 'Ada',
      })
    await respond(
      'GET',
      '/command-log?kind=respondent',
      paged([
        step('c3', 'ChangeAnswer'),
        step('c2', 'ChangeAnswer'),
        step('c1', 'StartForm', '2026-12-20T07:00:00Z', false),
      ]),
    )
    expect(rows()).toHaveLength(0)
    const [last, first] = batches()
    expect(last.textContent?.replace(/\s+/g, ' ')).toContain('2 steps on Ada')
    expect(last.querySelector('[data-testid=history-counts]')!.textContent).toBe(
      'answer changed \u00d72',
    )
    expect(last.textContent).toContain('by visitor ab12cd34')
    expect(last.querySelector('a')!.getAttribute('href')).toBe('/forms/f1/replay')
    expect(first.textContent?.replace(/\s+/g, ' ')).toContain('1 step on Ada')
    expect(first.querySelector('a')).toBeNull()
  })

  it('reads an unknown kind in the URL as the organisation', async () => {
    const { respond, select } = await open({ kind: 'everyone' })
    await respond('GET', '/auth/tenant', tenant)
    await respond('GET', '/command-log', paged([]))
    expect(select('Who').value).toBe('')
  })
})
