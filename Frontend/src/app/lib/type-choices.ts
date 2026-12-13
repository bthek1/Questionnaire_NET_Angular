import { forkJoin, map, type Observable } from 'rxjs'
import type { TypeOption } from '@/types'

/** Types a signed-in user may create from. `others` are public types of other organisations. */
export interface TypeChoices {
  own: TypeOption[]
  others: TypeOption[]
}

export function typeChoices(api: {
  ownOptions(): Observable<TypeOption[]>
  options(): Observable<TypeOption[]>
}): Observable<TypeChoices> {
  return forkJoin([api.ownOptions(), api.options()]).pipe(
    map(([own, usable]) => {
      const ids = new Set(own.map((t) => t.id))
      return { own, others: usable.filter((t) => !ids.has(t.id)) }
    }),
  )
}
