// Framework-free parts of the visual editor, ported from
// Frontend/src/components/formBuilder/VisualEditor.tsx.

export type Json = Record<string, unknown>
export type Path = (string | number)[]

// Properties rendered by the element editor. Anything else is listed read-only
// under "Other properties" and never written.
export const COMMON_KNOWN_PROPS = new Set(['type', 'name', 'title', 'isRequired', 'description', 'visibleIf'])

export const TYPE_EXTRA_PROPS: Record<string, string[]> = {
  radiogroup: ['choices', 'colCount'],
  checkbox: ['choices', 'colCount'],
  dropdown: ['choices'],
  tagbox: ['choices'],
  rating: ['rateMin', 'rateMax'],
  text: ['inputType'],
  html: ['html'],
  expression: ['expression'],
  boolean: [],
  comment: [],
}

// Too complex for inline editing; the editor shows a "use JSON mode" badge.
export const COMPLEX_TYPES = new Set([
  'imagepicker',
  'multipletext',
  'matrix',
  'matrixdropdown',
  'matrixdynamic',
  'panel',
  'paneldynamic',
])

export const KNOWN_SIMPLE_TYPES = new Set(Object.keys(TYPE_EXTRA_PROPS))

// Survey-level keys rendered by SurveySettings. Any other key shows the
// "unknown properties" badge.
export const KNOWN_SURVEY_PROPS = new Set([
  'title',
  'description',
  'locale',
  'showProgressBar',
  'showQuestionNumbers',
  'checkErrorsMode',
  'completedHtml',
  'pages',
  'elements',
])

export const TEXT_INPUT_TYPES = [
  'text',
  'number',
  'email',
  'date',
  'datetime-local',
  'time',
  'tel',
  'url',
  'password',
  'range',
  'color',
]

export function choicesToText(choices: unknown[]): string {
  return choices
    .map((c) => {
      if (typeof c === 'string') return c
      if (c && typeof c === 'object' && 'value' in c) {
        const obj = c as { value: string; text?: string }
        return obj.text ? `${obj.value} | ${obj.text}` : obj.value
      }
      return JSON.stringify(c)
    })
    .join('\n')
}

export function textToChoices(text: string): unknown[] {
  return text
    .split('\n')
    .map((line) => line.trim())
    .filter(Boolean)
    .map((line) => {
      if (line.includes(' | ')) {
        const idx = line.indexOf(' | ')
        return { value: line.slice(0, idx).trim(), text: line.slice(idx + 3).trim() }
      }
      return line
    })
}

export function otherProperties(element: Json, elType: string): [string, unknown][] {
  const known = new Set([...COMMON_KNOWN_PROPS, ...(TYPE_EXTRA_PROPS[elType] ?? [])])
  return Object.entries(element).filter(([k]) => !known.has(k))
}

export function str(value: unknown): string {
  return typeof value === 'string' ? value : ''
}
