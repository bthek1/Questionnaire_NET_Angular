import {
  HttpErrorResponse,
  HttpResponse,
  type HttpBackend,
  type HttpEvent,
  type HttpRequest,
} from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { Observable } from 'rxjs'
import type { FormSignalDto } from '@/types'
import type { RespondentCommand } from '@/lib/respondent-commands'
import type { SignalStream, SurveyTransport } from '@/lib/survey-transport'
import { NativeChannel } from './native'

function parse(body: string): unknown {
  if (!body) return null
  try {
    return JSON.parse(body)
  } catch {
    return body
  }
}

/**
 * Sends each HttpClient request to .NET, which calls the API with the app's cookies. The page
 * never holds a cookie or a token, and .NET passes only the endpoints of the form it opened.
 */
@Injectable({ providedIn: 'root' })
export class BridgeBackend implements HttpBackend {
  private readonly channel = inject(NativeChannel)

  handle(req: HttpRequest<unknown>): Observable<HttpEvent<unknown>> {
    return new Observable((subscriber) => {
      const id = this.channel.nextId()
      const url = req.urlWithParams
      const off = this.channel.on((message) => {
        if (message.type !== 'http' || message.id !== id) return
        off()
        const body = req.responseType === 'json' ? parse(message.body) : message.body
        if (message.status >= 200 && message.status < 300) {
          subscriber.next(new HttpResponse({ status: message.status, body, url }))
          subscriber.complete()
        } else {
          // Status 0: .NET could not reach the server, as a browser reports a network error.
          subscriber.error(new HttpErrorResponse({ status: message.status, error: body, url }))
        }
      })
      const body = req.serializeBody()
      this.channel.send({
        type: 'http',
        id,
        method: req.method,
        url,
        saves: this.channel.saveCount,
        ...(typeof body === 'string' ? { body } : {}),
      })
      return off
    })
  }
}

/** A FormStream whose events .NET reads. .NET ends it on an error answer; `open` starts again. */
class BridgeStream implements SignalStream {
  private id: number | undefined = undefined
  private off: (() => void) | undefined = undefined

  constructor(
    private readonly channel: NativeChannel,
    private readonly onSignal: (signal: FormSignalDto) => void,
  ) {}

  open(url: string) {
    if (this.id !== undefined) return
    const id = (this.id = this.channel.nextId())
    this.off = this.channel.on((message) => {
      if (!('id' in message) || message.id !== id) return
      if (message.type === 'signal')
        this.onSignal({ seq: message.seq, submitted: message.submitted })
      if (message.type === 'stream-closed') this.forget()
    })
    this.channel.send({ type: 'stream-open', id, url })
  }

  close() {
    if (this.id === undefined) return
    this.channel.send({ type: 'stream-close', id: this.id })
    this.forget()
  }

  private forget() {
    this.off?.()
    this.id = this.off = undefined
  }
}

export function bridgeTransport(channel: NativeChannel): SurveyTransport {
  return {
    // The app's own events, not the web view's: Android reports those late or not at all.
    page: {
      get hidden() {
        return channel.hidden
      },
      watch: (on) =>
        channel.on(({ type }) => {
          if (type === 'show') on.shown()
          if (type === 'hide') on.hidden()
          if (type === 'close') on.closed()
        }),
    },
    stream: (onSignal) => new BridgeStream(channel, onSignal),
    beacon: (url, body) => channel.send({ type: 'beacon', url, body: JSON.stringify(body) }),
    unsent: {
      load: (link) =>
        new Observable<RespondentCommand[]>((subscriber) => {
          const n = channel.nextSave()
          const off = channel.on((message) => {
            if (message.type !== 'unsent' || message.n !== n) return
            off()
            subscriber.next(message.commands)
            subscriber.complete()
          })
          channel.send({ type: 'unsent-load', n, link })
          return off
        }),
      save: (link, change) =>
        channel.send({ type: 'unsent', n: channel.nextSave(), link, ...change }),
    },
  }
}
