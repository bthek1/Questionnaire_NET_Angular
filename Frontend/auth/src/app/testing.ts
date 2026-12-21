import type { Type } from '@angular/core'
import { provideHttpClient, withInterceptors } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { provideRouter } from '@angular/router'
import { problemInterceptor } from '@shared/api/http'
import { FullPageNavigation } from '@shared/lib/sign-in'

/**
 * Renders a page with the real AuthService over HttpTestingController. Answer its requests
 * with `respond`; after other events call `settle`. `assign` records page loads into the
 * Forms app.
 */
export async function renderPage<T>(page: Type<T>, inputs: Record<string, unknown> = {}) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(withInterceptors([problemInterceptor])),
      provideHttpClientTesting(),
    ],
  })
  const http = TestBed.inject(HttpTestingController)
  const assign = vi.spyOn(TestBed.inject(FullPageNavigation), 'assign').mockReturnValue()
  const fixture = TestBed.createComponent(page)
  for (const [key, value] of Object.entries(inputs)) fixture.componentRef.setInput(key, value)
  fixture.detectChanges()
  TestBed.tick()

  // Not fixture.whenStable(): it also waits for every open HTTP request.
  const settle = async () => {
    for (let i = 0; i < 3; i++) {
      await new Promise((resolve) => setTimeout(resolve))
      TestBed.tick()
    }
  }

  /** Answers the one pending request for method + url. A number body is an error status. */
  const respond = async (method: string, url: string, body: unknown = null) => {
    const req = http.expectOne({ method, url: `/api${url}` })
    if (typeof body === 'number')
      req.flush({ detail: 'error' }, { status: body, statusText: 'Error' })
    else req.flush(body as object)
    await settle()
    return req.request
  }

  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? ''

  /** The button or link whose trimmed text is exactly `label`. */
  const button = (label: string) => {
    const all = (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('button, a')
    const found = [...all].filter((el) => el.textContent?.trim() === label)
    if (found.length === 0) throw new Error(`No button "${label}" in: ${text()}`)
    return found
  }

  return { fixture, http, respond, settle, text, button, assign }
}
