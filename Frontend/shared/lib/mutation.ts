import { signal } from '@angular/core'
import { firstValueFrom, type Observable } from 'rxjs'

// A small mutation helper: pending, error and success flags as signals, plus a
// promise-returning run(). Pages reload the affected resources after run().
export function mutation<A extends unknown[], R>(fn: (...args: A) => Observable<R>) {
  const pending = signal(false)
  const error = signal<Error | null>(null)
  const success = signal(false)

  async function run(...args: A): Promise<R> {
    pending.set(true)
    error.set(null)
    success.set(false)
    try {
      const result = await firstValueFrom(fn(...args), { defaultValue: undefined as R })
      success.set(true)
      return result
    } catch (e) {
      error.set(e instanceof Error ? e : new Error(String(e)))
      throw e
    } finally {
      pending.set(false)
    }
  }

  function reset() {
    error.set(null)
    success.set(false)
  }

  return {
    pending: pending.asReadonly(),
    error: error.asReadonly(),
    success: success.asReadonly(),
    run,
    reset,
  }
}

export type Mutation = ReturnType<typeof mutation>
