import { makeEntry } from '@/testing/fixtures'
import { changeLines, describeEntry, entityLink, respondentBatches } from './command-log'

describe('describeEntry', () => {
  it.each([
    ['created', 'form_type', 'Created form type'],
    ['updated', 'battery_type', 'Changed battery type'],
    ['deleted', 'form', 'Deleted form'],
    ['updated', 'battery', 'Changed battery'],
    ['renamed', 'user', 'renamed user'],
  ])('%s %s reads "%s"', (action, entity, text) => {
    expect(describeEntry(makeEntry({ action, entity }))).toBe(text)
  })

  it.each([
    ['SubmitForm', 'form', 'Submitted form'],
    ['RenameFormByToken', 'form', 'Renamed form'],
    ['RenameBatteryByToken', 'battery', 'Renamed battery'],
  ])('a visitor %s reads "%s"', (command, entity, text) => {
    expect(describeEntry(makeEntry({ command, entity, action: 'updated', userId: null }))).toBe(
      text,
    )
  })
})

describe('respondentBatches', () => {
  const row = (id: string, command: string, over: Partial<ReturnType<typeof makeEntry>> = {}) =>
    makeEntry({
      id,
      command,
      entity: 'form',
      entityId: 'f1',
      action: 'recorded',
      userId: null,
      visitor: 'v1',
      ...over,
    })

  it('counts the commands of one send of one browser to one form', () => {
    const batches = respondentBatches([
      row('c4', 'ChangeAnswer'),
      row('c3', 'ChangeAnswer'),
      row('c2', 'StartForm'),
      row('c1', 'ChangeAnswer'),
    ])
    expect(batches).toHaveLength(1)
    expect(batches[0]).toMatchObject({ id: 'c4', entityId: 'f1', visitor: 'v1', total: 4 })
    expect(batches[0].counts).toEqual(['started', 'answer changed \u00d73'])
  })

  it('starts a new batch for another time, browser or form', () => {
    const batches = respondentBatches([
      row('c4', 'OpenForm'),
      row('c3', 'CloseForm', { visitor: 'v2' }),
      row('c2', 'JumpTo', { entityId: 'f2' }),
      row('c1', 'CompleteForm', { at: '2026-12-20T07:00:00Z' }),
    ])
    expect(batches.map((b) => b.counts)).toEqual([
      ['opened'],
      ['closed'],
      ['looked back'],
      ['completed'],
    ])
  })

  it('keeps a command it does not know by its name, after the others', () => {
    expect(respondentBatches([row('c2', 'NewCommand'), row('c1', 'CloseForm')])[0].counts).toEqual([
      'closed',
      'NewCommand',
    ])
  })
})

describe('entityLink', () => {
  it.each([
    ['form_type', ['/form-types', 'x', 'json']],
    ['battery_type', ['/battery-types', 'x']],
    ['form', ['/forms', 'x', 'results']],
    ['battery', ['/batteries', 'x']],
    ['user', null],
  ])('links a %s to its page', (entity, link) => {
    expect(entityLink(makeEntry({ entity, entityId: 'x' }))).toEqual(link)
  })

  it('has no link once the row is gone', () => {
    expect(entityLink(makeEntry({ exists: false }))).toBeNull()
  })
})

describe('changeLines', () => {
  it('shows only the new values of a created row, and no ids', () => {
    const entry = makeEntry({
      action: 'created',
      changes: { title: { to: 'Intake' }, formJson: { toBytes: 2048 }, formTypeId: { to: 'id' } },
    })
    expect(changeLines(entry)).toEqual([
      { field: 'title', label: 'Title', from: '', to: 'Intake' },
      { field: 'formJson', label: 'Form JSON', from: '', to: '2.0 KB' },
    ])
  })

  it('shows old and new values of a change in people terms', () => {
    const entry = makeEntry({
      changes: {
        title: { from: 'A', to: 'B' },
        description: { to: 'New' },
        isPublic: { from: 'true', to: 'false' },
        formTypeIds: { from: 'a', to: 'a,b,c' },
        formJson: { fromBytes: 100, toBytes: 120 },
        answers: {},
        formTypeId: { from: 'a', to: 'b' },
        somethingNew: {},
      },
    })
    expect(changeLines(entry).map((l) => [l.label, l.from, l.to])).toEqual([
      ['Title', 'A', 'B'],
      ['Description', '(empty)', 'New'],
      ['Access', 'Public', 'Private'],
      ['Form types', '1 form type', '3 form types'],
      ['Form JSON', '100 B', '120 B'],
      ['Answers', '', 'changed'],
      ['Form type', '', 'changed'],
      ['somethingNew', '', 'changed'],
    ])
  })

  it('counts an empty list of form types as none', () => {
    const entry = makeEntry({ changes: { formTypeIds: { from: 'a', to: '' } } })
    expect(changeLines(entry)[0].to).toBe('0 form types')
  })
})
