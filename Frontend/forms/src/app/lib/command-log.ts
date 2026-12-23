import type { CommandLogEntry, FieldChange } from '@/types'
import { formatBytes } from './format'
import { GUID, type ListFilters, type SortOption } from './paged-list'

// The change history (issue #26): owner edits, visitor writes and respondent commands (issue #31).
// The API sends the raw change of each field; these turn it into text for people.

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

/** Who wrote the rows. No `kind` in the URL means the users of the organisation. */
export type HistoryKind = 'owner' | 'visitor' | 'respondent'

export const KIND_LABEL: Record<HistoryKind, string> = {
  owner: 'Your organisation',
  visitor: 'Visitors',
  respondent: 'Respondents',
}

export const HISTORY_FILTERS: ListFilters = {
  kind: /^(visitor|respondent)$/,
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

// Commands whose action alone reads wrong: a submit updates the form.
const COMMAND_LABEL: Record<string, string> = {
  SubmitForm: 'Submitted',
  RenameFormByToken: 'Renamed',
  RenameBatteryByToken: 'Renamed',
}

/** The respondent commands, in the words of the history panel. */
export const RESPONDENT_LABEL: Record<string, string> = {
  StartForm: 'started',
  ChangeAnswer: 'answer changed',
  ChangePage: 'page changed',
  JumpTo: 'looked back',
  CompleteForm: 'completed',
  OpenForm: 'opened',
  CloseForm: 'closed',
}

/** "Created form type", "Changed battery", "Submitted form". */
export function describeEntry(entry: CommandLogEntry): string {
  const kind = ENTITY_LABEL[entry.entity as AuditEntity] ?? entry.entity
  const action = COMMAND_LABEL[entry.command] ?? ACTION_LABEL[entry.action] ?? entry.action
  return `${action} ${kind.toLowerCase()}`
}

/** One batch of respondent commands: what one browser sent to one form at one time. */
export interface RespondentBatch {
  id: string
  at: string
  entityId: string
  label: string
  visitor: string | null
  exists: boolean
  /** "started, answer changed \u00d73": each command once, in the order of RESPONDENT_LABEL. */
  counts: string[]
  total: number
}

const COMMAND_ORDER = Object.keys(RESPONDENT_LABEL)

function order(command: string): number {
  const i = COMMAND_ORDER.indexOf(command)
  return i < 0 ? COMMAND_ORDER.length : i
}

function counted(command: string, count: number): string {
  const label = RESPONDENT_LABEL[command] ?? command
  return count === 1 ? label : `${label} \u00d7${count}`
}

/**
 * Groups neighbouring respondent rows of one form, browser and time into one batch. The rows
 * never hold answers, so a count is all there is to show; the replay shows the rest.
 */
export function respondentBatches(entries: readonly CommandLogEntry[]): RespondentBatch[] {
  const batches: { first: CommandLogEntry; commands: Map<string, number> }[] = []
  for (const entry of entries) {
    const last = batches.at(-1)
    if (
      last &&
      last.first.entityId === entry.entityId &&
      last.first.visitor === entry.visitor &&
      last.first.at === entry.at
    ) {
      last.commands.set(entry.command, (last.commands.get(entry.command) ?? 0) + 1)
    } else {
      batches.push({ first: entry, commands: new Map([[entry.command, 1]]) })
    }
  }
  return batches.map(({ first, commands }) => ({
    id: first.id,
    at: first.at,
    entityId: first.entityId,
    label: first.label,
    visitor: first.visitor,
    exists: first.exists,
    // The rows of one send share a time, and the API orders those by a random id.
    counts: [...commands]
      .sort(([a], [b]) => order(a) - order(b))
      .map(([command, count]) => counted(command, count)),
    total: [...commands.values()].reduce((a, b) => a + b, 0),
  }))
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
