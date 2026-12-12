import { FakeEventSource } from '@/testing/event-source'
import { FormStream } from './form-stream'

beforeEach(() => {
  FakeEventSource.all = []
  vi.stubGlobal('EventSource', FakeEventSource)
})
afterEach(() => vi.unstubAllGlobals())

describe('FormStream', () => {
  it('passes on each signal, and ignores pings', () => {
    const onSignal = vi.fn()
    new FormStream(onSignal).open('/stream')
    const [source] = FakeEventSource.all
    expect(source.url).toBe('/stream')
    source.dispatchEvent(new MessageEvent('ping', { data: '{"seq":null,"submitted":false}' }))
    source.changed({ seq: 42 })
    expect(onSignal.mock.calls).toEqual([[{ seq: 42, submitted: false }]])
  })

  it('opens once, and again only after a close or when the browser gave up', () => {
    const stream = new FormStream(vi.fn())
    stream.open('/stream')
    stream.open('/stream')
    expect(FakeEventSource.all).toHaveLength(1)
    FakeEventSource.all[0].readyState = FakeEventSource.CLOSED
    stream.open('/stream')
    expect(FakeEventSource.all).toHaveLength(2)
    stream.close()
    expect(FakeEventSource.open).toHaveLength(0)
    stream.open('/stream')
    expect(FakeEventSource.open).toHaveLength(1)
  })

  it('does nothing in a browser without EventSource', () => {
    vi.stubGlobal('EventSource', undefined)
    const stream = new FormStream(vi.fn())
    stream.open('/stream')
    stream.close()
    expect(FakeEventSource.all).toHaveLength(0)
  })
})
