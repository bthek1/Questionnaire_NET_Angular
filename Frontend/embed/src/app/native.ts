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

export type NativeMessage = { type: 'ready' } | { type: 'completed'; data: object }

/** Tells the app what happened. In a browser (dev and specs) it only logs. */
export function tellNative(message: NativeMessage, target: Window = window) {
  const text = JSON.stringify(message)
  if (target.HybridWebView) target.HybridWebView.SendRawMessage(text)
  else console.info('[native]', text)
}
