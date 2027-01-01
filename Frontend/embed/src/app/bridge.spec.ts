import { HttpBackend, HttpClient, HttpErrorResponse, provideHttpClient } from '@angular/common/http'
import { TestBed } from '@angular/core/testing'
import { firstValueFrom } from 'rxjs'
import { BridgeBackend, bridgeTransport } from './bridge'
import { NATIVE_WINDOW, NativeChannel, type FromNative, type ToNative } from './native'

/** A window with the HybridWebView object: records what the page sends, and answers like .NET. */
function fakeApp() {
  const target = new EventTarget() as Window & EventTarget
  const sent: ToNative[] = []
  target.HybridWebView = {
    SendRawMessage: (m: string) => void sent.push(JSON.parse(m) as ToNative),
    InvokeDotNet: vi.fn(),
  }
  const reply = (message: FromNative) =>
    target.dispatchEvent(
      new CustomEvent('HybridWebViewMessageReceived', {
        detail: { message: JSON.stringify(message) },
      }),
    )
  TestBed.configureTestingModule({
    providers: [
      { provide: NATIVE_WINDOW, useValue: target },
      provideHttpClient(),
      { provide: HttpBackend, useExisting: BridgeBackend },
    ],
  })
  return { sent, reply, http: TestBed.inject(HttpClient), channel: TestBed.inject(NativeChannel) }
}

describe('NativeChannel', () => {
  it('knows whether it runs in the app', () => {
    const { channel } = fakeApp()
    expect(channel.native).toBe(true)
  })
})

describe('BridgeBackend', () => {
  it('sends the request to .NET and returns its answer', async () => {
    const { sent, reply, http } = fakeApp()
    const answer = firstValueFrom(
      http.post<{ ok: boolean }>('/api/x/commands', { commands: [] }, { params: { after: 3 } }),
    )

    expect(sent).toEqual([
      {
        type: 'http',
        saves: 0,
        id: 1,
        method: 'POST',
        url: '/api/x/commands?after=3',
        body: '{"commands":[]}',
      },
    ])
    reply({ type: 'http', id: 2, status: 500, body: '' })
    reply({ type: 'http', id: 1, status: 200, body: '{"ok":true}' })
    expect(await answer).toEqual({ ok: true })
  })

  it('sends no body with a GET, and an empty answer is null', async () => {
    const { sent, reply, http } = fakeApp()
    const answer = firstValueFrom(http.get('/api/x'))
    expect(sent[0]).toEqual({ type: 'http', id: 1, method: 'GET', url: '/api/x', saves: 0 })
    reply({ type: 'http', id: 1, status: 204, body: '' })
    expect(await answer).toBeNull()
  })

  it('turns an error status into an HttpErrorResponse with the problem', async () => {
    const { reply, http } = fakeApp()
    const answer = firstValueFrom(http.get('/api/x'))
    reply({ type: 'http', id: 1, status: 404, body: '{"detail":"Not found."}' })
    const error = (await answer.catch((e: unknown) => e)) as HttpErrorResponse
    expect(error).toBeInstanceOf(HttpErrorResponse)
    expect([error.status, error.error]).toEqual([404, { detail: 'Not found.' }])
  })

  it('reports an unreachable server as status 0, and keeps a body that is not JSON', async () => {
    const { reply, http } = fakeApp()
    const answer = firstValueFrom(http.get('/api/x'))
    reply({ type: 'http', id: 1, status: 0, body: 'Connection refused' })
    const error = (await answer.catch((e: unknown) => e)) as HttpErrorResponse
    expect([error.status, error.error]).toEqual([0, 'Connection refused'])
  })
})

describe('bridgeTransport', () => {
  it('opens one stream, passes its signals on, and closes it', () => {
    const { sent, reply, channel } = fakeApp()
    const signals: unknown[] = []
    const stream = bridgeTransport(channel).stream((s) => signals.push(s))

    stream.open('/api/x/commands/stream')
    stream.open('/api/x/commands/stream')
    expect(sent).toEqual([{ type: 'stream-open', id: 1, url: '/api/x/commands/stream' }])

    reply({ type: 'signal', id: 1, seq: 4, submitted: false })
    reply({ type: 'signal', id: 9, seq: 5, submitted: false })
    expect(signals).toEqual([{ seq: 4, submitted: false }])

    stream.close()
    reply({ type: 'signal', id: 1, seq: 6, submitted: false })
    expect(sent.at(-1)).toEqual({ type: 'stream-close', id: 1 })
    expect(signals).toHaveLength(1)
  })

  it('opens again after .NET ended the stream', () => {
    const { sent, reply, channel } = fakeApp()
    const stream = bridgeTransport(channel).stream(() => undefined)
    stream.open('/s')
    reply({ type: 'stream-closed', id: 1 })
    stream.open('/s')
    stream.close()
    stream.close()
    expect(sent).toEqual([
      { type: 'stream-open', id: 1, url: '/s' },
      { type: 'stream-open', id: 2, url: '/s' },
      { type: 'stream-close', id: 2 },
    ])
  })

  it('follows the app to the background and back, and forgets when told', () => {
    const { reply, channel } = fakeApp()
    // Before anyone watches: the app may go to the background while the form loads.
    reply({ type: 'hide' })
    const { page } = bridgeTransport(channel)
    expect(page.hidden).toBe(true)

    const seen: string[] = []
    const unwatch = page.watch({
      shown: () => seen.push(`shown ${page.hidden}`),
      hidden: () => seen.push(`hidden ${page.hidden}`),
      closed: () => seen.push('closed'),
      reopened: () => seen.push('reopened'),
    })
    reply({ type: 'show' })
    reply({ type: 'hide' })
    reply({ type: 'close' })
    expect(seen).toEqual(['shown false', 'hidden true', 'closed'])
    unwatch()
    reply({ type: 'show' })
    expect(seen).toHaveLength(3)
  })

  it('answers close after the last beacon, with the number of beacons', () => {
    const { sent, reply, channel } = fakeApp()
    const transport = bridgeTransport(channel)
    const send = () => transport.beacon('/c', {})
    transport.page.watch({ shown: vi.fn(), hidden: send, closed: send, reopened: vi.fn() })
    reply({ type: 'hide' })
    reply({ type: 'close' })
    expect(sent.map((m) => m.type)).toEqual(['beacon', 'beacon', 'closed'])
    expect(sent.at(-1)).toEqual({ type: 'closed', beacons: 2, saves: 0 })
  })

  it('answers close when no form is open', () => {
    const { sent, reply } = fakeApp()
    reply({ type: 'close' })
    expect(sent).toEqual([{ type: 'closed', beacons: 0, saves: 0 }])
  })

  it('numbers what it saves and loads, and says on close how much there was', () => {
    const { sent, reply, channel } = fakeApp()
    const { unsent } = bridgeTransport(channel)
    const link = { tenant: 'org', token: 'tok' }
    const kept = { seq: 3, at: '2026-01-01T00:00:00Z', command: 'OpenForm', payload: {} } as const
    const loaded: unknown[] = []

    unsent.load(link).subscribe((commands) => loaded.push(commands))
    unsent.save(link, { through: 2, commands: [kept], replace: false })
    expect(sent).toEqual([
      { type: 'unsent-load', n: 1, link },
      { type: 'unsent', n: 2, link, through: 2, commands: [kept], replace: false },
    ])
    reply({ type: 'unsent', n: 9, commands: [] })
    expect(loaded).toEqual([])
    reply({ type: 'unsent', n: 1, commands: [kept] })
    expect(loaded).toEqual([[kept]])

    reply({ type: 'close' })
    expect(sent.at(-1)).toEqual({ type: 'closed', beacons: 0, saves: 2 })
  })

  it('beacons the body as JSON', () => {
    const { sent, channel } = fakeApp()
    bridgeTransport(channel).beacon('/api/x/commands', { commands: [1] })
    expect(sent).toEqual([{ type: 'beacon', url: '/api/x/commands', body: '{"commands":[1]}' }])
  })
})
