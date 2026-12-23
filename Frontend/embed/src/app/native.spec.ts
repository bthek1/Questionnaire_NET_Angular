import { tellNative } from './native'

describe('tellNative', () => {
  it('sends a raw message to the app', () => {
    const sent: string[] = []
    const target = {
      HybridWebView: { SendRawMessage: (m: string) => sent.push(m), InvokeDotNet: vi.fn() },
    } as unknown as Window
    tellNative({ type: 'completed', data: { name: 'Ann' } }, target)
    expect(sent).toEqual(['{"type":"completed","data":{"name":"Ann"}}'])
  })

  it('only logs in a plain browser', () => {
    const log = vi.spyOn(console, 'info').mockImplementation(() => undefined)
    tellNative({ type: 'ready' }, {} as Window)
    expect(log).toHaveBeenCalledWith('[native]', '{"type":"ready"}')
    log.mockRestore()
  })
})
