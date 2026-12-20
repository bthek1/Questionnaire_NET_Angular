import { makeEntry } from '@/testing/fixtures'
import { changeLines, describeEntry, entityLink } from './command-log'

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
