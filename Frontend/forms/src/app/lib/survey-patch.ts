/**
 * Pure helpers for applying targeted patches to a SurveyJS JSON object.
 * Every function returns a new object — the original is never mutated.
 * These are the building blocks for the visual editor's "surgical edit" model:
 * a user action produces one small patch to the JSON rather than a full rebuild.
 */

// eslint-disable-next-line @typescript-eslint/no-explicit-any
type SurveyJson = Record<string, any>

/**
 * Return a new JSON object (or array) with the value at `path` replaced by `value`.
 * All sibling and ancestor keys are preserved exactly — deep-cloned shallowly only
 * along the path from root to the target.
 *
 * `path` is an array of string keys (object property) or number indices (array element).
 * An empty path replaces the root object itself.
 *
 * @example
 * patchSurveyJson(json, ['pages', 0, 'elements', 1, 'title'], 'New title')
 */
export function patchSurveyJson(
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  json: SurveyJson | any[],
  path: (string | number)[],
  value: unknown,
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
): SurveyJson | any[] {
  if (path.length === 0) {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    return value as SurveyJson | any[]
  }

  const [head, ...tail] = path

  if (Array.isArray(json)) {
    const idx = head as number
    const arr = [...json]
    arr[idx] = tail.length === 0 ? value : patchSurveyJson(arr[idx] ?? {}, tail, value)
    return arr
  }

  return {
    ...json,
    [head]:
      tail.length === 0 ? value : patchSurveyJson((json[head] ?? {}) as SurveyJson, tail, value),
  }
}

/**
 * Return a new JSON object with the array at `arrayPath` spliced:
 * `deleteCount` items removed starting at `index`, then `items` inserted.
 * This covers add-element, delete-element, and reorder operations.
 *
 * @example
 * // Delete element at index 2 of page 0
 * spliceJsonArray(json, ['pages', 0, 'elements'], 2, 1)
 *
 * // Insert a new page at the end
 * spliceJsonArray(json, ['pages'], json.pages.length, 0, { name: 'page2', elements: [] })
 */
export function spliceJsonArray(
  json: SurveyJson,
  arrayPath: (string | number)[],
  index: number,
  deleteCount: number,
  ...items: unknown[]
): SurveyJson {
  const arr: unknown[] = [...((getNestedValue(json, arrayPath) as unknown[]) ?? [])]
  arr.splice(index, deleteCount, ...items)
  return patchSurveyJson(json, arrayPath, arr) as SurveyJson
}

/**
 * Read the value at a nested path without modifying anything.
 * Returns `undefined` if any segment along the path is nullish.
 */
export function getNestedValue(
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  obj: SurveyJson | any,
  path: (string | number)[],
): unknown {
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  let current: any = obj
  for (const key of path) {
    if (current == null) return undefined
    current = current[key]
  }
  return current
}
