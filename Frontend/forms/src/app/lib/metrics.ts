import { Model } from 'survey-core'

export interface MetricResult {
  name: string
  label: string
  value: unknown
}

/** Convert snake_case / camelCase names to "Title Case" for display. */
export function formatLabel(name: string): string {
  return name
    .replace(/_/g, ' ')
    .replace(/([a-z])([A-Z])/g, '$1 $2')
    .replace(/\b\w/g, (c) => c.toUpperCase())
}

/**
 * Evaluate all calculatedValues from the surveyJson against the stored answers.
 *
 * Creates a fresh SurveyJS Model, injects answers, and reads `model.calculatedValues`.
 * Used as a fallback when stored `metrics` are not available (pre-PLAN-15 records).
 */
export function evaluateMetrics(
  surveyJson: object,
  answers: Record<string, unknown>,
): MetricResult[] {
  const json = surveyJson as Record<string, unknown>
  const calcDefs = Array.isArray(json.calculatedValues)
    ? (json.calculatedValues as Array<{ name: string; title?: string }>)
    : []
  if (calcDefs.length === 0) return []

  const labelByName = Object.fromEntries(
    calcDefs.map((d) => [d.name, d.title ? String(d.title) : formatLabel(d.name)]),
  )

  const model = new Model(surveyJson)
  model.data = answers

  const cvMap = new Map(
    (model.calculatedValues as Array<{ name: string; value: unknown }>).map((cv) => [
      cv.name,
      cv.value,
    ]),
  )

  return calcDefs
    .filter((def) => def.name in labelByName)
    .map((def) => ({
      name: def.name,
      label: labelByName[def.name],
      value: cvMap.has(def.name) ? cvMap.get(def.name) : answers[def.name],
    }))
}

/**
 * Convert a stored `metrics` record to `MetricResult[]` using label definitions
 * from `surveyJson.calculatedValues`. No Model instantiation needed.
 */
export function metricsFromStored(
  surveyJson: object,
  storedMetrics: Record<string, unknown>,
): MetricResult[] {
  const json = surveyJson as Record<string, unknown>
  const calcDefs = Array.isArray(json.calculatedValues)
    ? (json.calculatedValues as Array<{ name: string; title?: string }>)
    : []
  if (calcDefs.length === 0) return []

  return calcDefs
    .filter((def) => def.name in storedMetrics)
    .map((def) => ({
      name: def.name,
      label: def.title ? String(def.title) : formatLabel(def.name),
      value: storedMetrics[def.name],
    }))
}
