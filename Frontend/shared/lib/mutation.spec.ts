import { EMPTY, Subject, of, throwError } from 'rxjs'
import { mutation } from './mutation'

describe('mutation()', () => {
  it('is pending while the request runs, then succeeds with its value', async () => {
    const response = new Subject<number>()
    const m = mutation((n: number) => {
      expect(n).toBe(7)
      return response
    })

    const done = m.run(7)
    expect(m.pending()).toBe(true)
    expect(m.success()).toBe(false)

    response.next(42)
    response.complete()
    await expect(done).resolves.toBe(42)
    expect(m.pending()).toBe(false)
    expect(m.success()).toBe(true)
    expect(m.error()).toBeNull()
  })

  it('stores the error, rethrows it and clears pending', async () => {
    const m = mutation(() => throwError(() => new Error('Name is required')))

    await expect(m.run()).rejects.toThrow('Name is required')
    expect(m.error()?.message).toBe('Name is required')
    expect(m.pending()).toBe(false)
    expect(m.success()).toBe(false)
  })

  it('wraps a non-Error rejection in an Error', async () => {
    const m = mutation(() => throwError(() => 'boom'))

    await expect(m.run()).rejects.toBe('boom')
    expect(m.error()).toBeInstanceOf(Error)
    expect(m.error()?.message).toBe('boom')
  })

  it('resolves undefined for an empty response such as a 204', async () => {
    const m = mutation(() => EMPTY)

    await expect(m.run()).resolves.toBeUndefined()
    expect(m.success()).toBe(true)
  })

  it('clears the previous error on the next run, and reset() clears both flags', async () => {
    let fail = true
    const m = mutation(() => (fail ? throwError(() => new Error('first')) : of('ok')))

    await m.run().catch(() => undefined)
    expect(m.error()).not.toBeNull()

    fail = false
    await m.run()
    expect(m.error()).toBeNull()
    expect(m.success()).toBe(true)

    m.reset()
    expect(m.success()).toBe(false)
    expect(m.error()).toBeNull()
  })
})
