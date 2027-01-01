import { Injectable, InjectionToken, inject } from '@angular/core'
import type { ShareLink } from '@/api/public.service'
import type { RespondentCommand } from '@/lib/respondent-commands'
import type { UnsentChange } from '@/lib/survey-transport'

/** The object that the MAUI HybridWebView puts on `window`. Missing in a plain browser. */
interface HybridWebView {
  SendRawMessage(message: string): void
  InvokeDotNet(method: string, params?: unknown[]): Promise<unknown>
}

declare global {
  interface Window {
    HybridWebView?: HybridWebView
  }
}

/** What the page tells the app. The bridge protocol is also in SurveyBridge.cs. */
export type ToNative =
  | { type: 'hello' }
  | { type: 'ready' }
  | { type: 'completed'; data: object }
  | { type: 'submitted' }
  | { type: 'sign-in' }
  /** `saves`: how many `unsent` messages came before it, because it can overtake them. */
  | { type: 'http'; id: number; method: string; url: string; saves: number; body?: string }
  | { type: 'beacon'; url: string; body: string }
  | { type: 'stream-open'; id: number; url: string }
  | { type: 'stream-close'; id: number }
  | ({ type: 'unsent'; n: number; link: ShareLink } & UnsentChange)
  | { type: 'unsent-load'; n: number; link: ShareLink }
  | { type: 'closed'; beacons: number; saves: number }
  | { type: 'part'; id: number; index: number; count: number; text: string }

/**
 * A form completed on this phone. `saved`: it waits until the server is in reach. `review`: others
 * changed it first, so the person completes it again.
 */
export type SubmitState = 'saved' | 'sent' | 'review'

/** What the app tells the page. */
export type FromNative =
  | {
      type: 'open'
      link: ShareLink | null
      slot: boolean
      signedIn: boolean
      state?: SubmitState | null
    }
  /** What came of a completed form that had to wait. Null: refused, so the form opens again. */
  | { type: 'submit'; state: SubmitState | null }
  | { type: 'signed-in' }
  | { type: 'http'; id: number; status: number; body: string }
  | { type: 'signal'; id: number; seq: number | null; submitted: boolean }
  | { type: 'stream-closed'; id: number }
  | { type: 'unsent'; n: number; commands: RespondentCommand[] }
  | { type: 'show' | 'hide' | 'close' }

/**
 * A longer message goes in parts, which .NET puts together. Android carries a message in a request
 * header, and only messages up to 4 MB were seen to arrive; a photo is larger.
 */
export const PART_CHARS = 1024 * 1024
let lastPartId = 0

/** Tells the app what happened. In a browser (dev and specs) it only logs. */
export function tellNative(message: ToNative, target: Window = window) {
  const text = JSON.stringify(message)
  const app = target.HybridWebView
  if (!app) return console.info('[native]', text)
  if (text.length <= PART_CHARS) return app.SendRawMessage(text)
  const id = ++lastPartId
  const count = Math.ceil(text.length / PART_CHARS)
  for (let index = 0; index < count; index++) {
    const part = text.slice(index * PART_CHARS, (index + 1) * PART_CHARS)
    app.SendRawMessage(JSON.stringify({ type: 'part', id, index, count, text: part }))
  }
}

export const NATIVE_WINDOW = new InjectionToken<Window>('NATIVE_WINDOW', { factory: () => window })

/** Messages both ways, with ids that pair a request with its answer. */
@Injectable({ providedIn: 'root' })
export class NativeChannel {
  private readonly target = inject(NATIVE_WINDOW)
  private readonly listeners = new Set<(message: FromNative) => void>()
  private lastId = 0
  private beacons = 0
  private saves = 0
  private isHidden = false

  constructor() {
    this.target.addEventListener('HybridWebViewMessageReceived', (e) => {
      const message = JSON.parse(
        (e as CustomEvent<{ message: string }>).detail.message,
      ) as FromNative
      if (message.type === 'show' || message.type === 'hide') {
        this.isHidden = message.type === 'hide'
      }
      for (const listener of [...this.listeners]) listener(message)
      // Messages can overtake each other on the way to .NET, so it waits for this many.
      if (message.type === 'close')
        this.send({ type: 'closed', beacons: this.beacons, saves: this.saves })
    })
  }

  /** Inside the app, not a plain browser. */
  get native() {
    return !!this.target.HybridWebView
  }

  /** The app is in the background, or shows another screen. */
  get hidden() {
    return this.isHidden
  }

  nextId() {
    return ++this.lastId
  }

  get saveCount() {
    return this.saves
  }

  /** Numbers the `unsent` messages without a gap: .NET puts them back in this order. */
  nextSave() {
    return ++this.saves
  }

  send(message: ToNative) {
    if (message.type === 'beacon') this.beacons++
    tellNative(message, this.target)
  }

  /** Returns the function that stops listening. */
  on(listener: (message: FromNative) => void): () => void {
    this.listeners.add(listener)
    return () => this.listeners.delete(listener)
  }
}
