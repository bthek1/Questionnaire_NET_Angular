import { Injectable, InjectionToken, inject } from '@angular/core'
import type { ShareLink } from '@/api/public.service'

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
  | { type: 'http'; id: number; method: string; url: string; body?: string }
  | { type: 'beacon'; url: string; body: string }
  | { type: 'stream-open'; id: number; url: string }
  | { type: 'stream-close'; id: number }

/** What the app tells the page. */
export type FromNative =
  | { type: 'open'; link: ShareLink | null }
  | { type: 'http'; id: number; status: number; body: string }
  | { type: 'signal'; id: number; seq: number | null; submitted: boolean }
  | { type: 'stream-closed'; id: number }

/** Tells the app what happened. In a browser (dev and specs) it only logs. */
export function tellNative(message: ToNative, target: Window = window) {
  const text = JSON.stringify(message)
  if (target.HybridWebView) target.HybridWebView.SendRawMessage(text)
  else console.info('[native]', text)
}

export const NATIVE_WINDOW = new InjectionToken<Window>('NATIVE_WINDOW', { factory: () => window })

/** Messages both ways, with ids that pair a request with its answer. */
@Injectable({ providedIn: 'root' })
export class NativeChannel {
  private readonly target = inject(NATIVE_WINDOW)
  private readonly listeners = new Set<(message: FromNative) => void>()
  private lastId = 0

  constructor() {
    this.target.addEventListener('HybridWebViewMessageReceived', (e) => {
      const message = JSON.parse(
        (e as CustomEvent<{ message: string }>).detail.message,
      ) as FromNative
      for (const listener of [...this.listeners]) listener(message)
    })
  }

  /** Inside the app, not a plain browser. */
  get native() {
    return !!this.target.HybridWebView
  }

  nextId() {
    return ++this.lastId
  }

  send(message: ToNative) {
    tellNative(message, this.target)
  }

  /** Returns the function that stops listening. */
  on(listener: (message: FromNative) => void): () => void {
    this.listeners.add(listener)
    return () => this.listeners.delete(listener)
  }
}
