import { PART_CHARS, tellNative } from './native'

describe('tellNative', () => {
  it('sends a raw message to the app', () => {
    const sent: string[] = []
    const target = {
      HybridWebView: { SendRawMessage: (m: string) => sent.push(m), InvokeDotNet: vi.fn() },
    } as unknown as Window
    tellNative({ type: 'completed', data: { name: 'Ann' } }, target)
    expect(sent).toEqual(['{"type":"completed","data":{"name":"Ann"}}'])
  })

  it('sends a long message in parts that make up the whole', () => {
    const sent: string[] = []
    const target = {
      HybridWebView: { SendRawMessage: (m: string) => sent.push(m), InvokeDotNet: vi.fn() },
    } as unknown as Window
    const message = { type: 'beacon', url: '/x', body: 'é"'.repeat(PART_CHARS) } as const
    tellNative(message, target)
    const parts = sent.map((m) => JSON.parse(m) as { count: number; text: string })
    expect(parts.length).toBeGreaterThan(2)
    expect(parts.every((p) => p.count === parts.length)).toBe(true)
    expect(JSON.parse(parts.map((p) => p.text).join(''))).toEqual(message)
  })

  it('only logs in a plain browser', () => {
    const log = vi.spyOn(console, 'info').mockImplementation(() => undefined)
    tellNative({ type: 'ready' }, {} as Window)
    expect(log).toHaveBeenCalledWith('[native]', '{"type":"ready"}')
    log.mockRestore()
  })
})
