import type { CommandLogEntry, FieldChange } from '@/types'
import { formatBytes } from './format'
import { GUID, type ListFilters, type SortOption } from './paged-list'

// The change history of owner edits (issue #26). The API sends the raw change of each field;
// these turn it into text for people.

export type AuditEntity = 'form_type' | 'battery_type' | 'form' | 'battery'

export const ENTITY_LABEL: Record<AuditEntity, string> = {
  form_type: 'Form type',
  battery_type: 'Battery type',
  form: 'Form',
  battery: 'Battery',
}

export const HISTORY_SORTS: readonly SortOption[] = [
  { value: '', label: 'Newest first' },
  { value: 'at', label: 'Oldest first' },
]

export const HISTORY_FILTERS: ListFilters = {
  entity: /^(form_type|battery_type|form|battery)$/,
  entityId: GUID,
  userId: GUID,
}

const ACTION_LABEL: Record<string, string> = {
  created: 'Created',
  updated: 'Changed',
  deleted: 'Deleted',
}

const FIELD_LABEL: Record<string, string> = {
  title: 'Title',
  name: 'Name',
  description: 'Description',
  formJson: 'Form JSON',
  isPublic: 'Access',
  formTypeId: 'Form type',
  formTypeIds: 'Form types',
  batteryTypeId: 'Battery type',
  answers: 'Answers',
  metrics: 'Metrics',
}

/** "Created form type", "Changed battery". */
export function describeEntry(entry: CommandLogEntry): string {
  const kind = ENTITY_LABEL[entry.entity as AuditEntity] ?? entry.entity
  return `${ACTION_LABEL[entry.action] ?? entry.action} ${kind.toLowerCase()}`
}

/** Where the row is now. Only for a row that still exists. */
export function entityLink(entry: CommandLogEntry): string[] | null {
  if (!entry.exists) return null
  switch (entry.entity) {
    case 'form_type':
      return ['/form-types', entry.entityId, 'json']
    case 'battery_type':
      return ['/battery-types', entry.entityId]
    case 'form':
      return ['/forms', entry.entityId, 'results']
    case 'battery':
      return ['/batteries', entry.entityId]
    default:
      return null
  }
}

export interface ChangeLine {
  field: string
  label: string
  /** Empty when the value was not kept, such as answers. */
  from: string
  to: string
}

function value(field: string, text: string | null | undefined): string {
  if (field === 'formTypeIds') {
    const count = text ? text.split(',').length : 0
    return `${count} form type${count === 1 ? '' : 's'}`
  }
  if (text == null || text === '') return '(empty)'
  if (field === 'isPublic') return text === 'true' ? 'Public' : 'Private'
  return text
}

/** One line per field, in the order the API sent them. */
export function changeLines(entry: CommandLogEntry): ChangeLine[] {
  const created = entry.action === 'created'
  return Object.entries(entry.changes).flatMap(([field, change]: [string, FieldChange]) => {
    const label = FIELD_LABEL[field] ?? field
    // An id means nothing to a reader, and the type of a new row is in its own history.
    if (field.endsWith('Id')) return created ? [] : [{ field, label, from: '', to: 'changed' }]
    if (change.toBytes != null) {
      return {
        field,
        label,
        from: created || change.fromBytes == null ? '' : formatBytes(change.fromBytes),
        to: formatBytes(change.toBytes),
      }
    }
    if (change.to === undefined && change.from === undefined) {
      // Values that the log never keeps, such as answers.
      return { field, label, from: '', to: 'changed' }
    }
    return {
      field,
      label,
      from: created ? '' : value(field, change.from),
      to: value(field, change.to),
    }
  })
}
