import { Component, input, output, type Type } from '@angular/core'
import { provideHttpClient, withInterceptors } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { By } from '@angular/platform-browser'
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router'
import { AuthService } from '@shared/api/auth.service'
import { of } from 'rxjs'
import { apiInterceptor } from '@/api/http'
import { SurveyRenderer, type ValueChange } from '@/survey/survey-renderer'
import type { Step } from '@/lib/respondent-commands'

/** Stands in for SurveyRenderer so page specs do not render SurveyJS in jsdom. */
@Component({
  selector: 'app-survey-renderer',
  template: `<div data-testid="survey-renderer">{{ title() }}</div>`,
})
export class StubSurveyRenderer {
  readonly surveyJson = input.required<object>()
  readonly theme = input('')
  readonly priorAnswers = input<Record<string, unknown> | undefined>(undefined)
  readonly complete = output<object>()
  readonly ready = output<Step>()
  readonly valueChanged = output<ValueChange>()
  readonly pageChanged = output<number>()
  readonly readOnly = input(false)
  readonly restore = vi.fn((step: Step) => step)
  readonly merge = vi.fn<(changes: readonly { name: string; value?: unknown }[]) => void>()
  readonly reveal = vi.fn<(name: string) => void>()
  protected title() {
    return (this.surveyJson() as { title?: string }).title ?? ''
  }
}

/**
 * Renders a routed page with the real API services over HttpTestingController.
 * Answer its requests with `respond`; after other events call `settle`.
 */
export async function renderPage<T>(
  page: Type<T>,
  inputs: Record<string, unknown> = {},
  /** Child components that import SurveyRenderer themselves. */
  rendererHosts: Type<unknown>[] = [],
  /** Loads a user of the organisation 'org' first, for pages that show share links. */
  signedIn = false,
  queryParams: Record<string, string> = {},
) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(withInterceptors([apiInterceptor])),
      provideHttpClientTesting(),
    ],
  })
  for (const host of [page, ...rendererHosts]) {
    TestBed.overrideComponent(host, {
      remove: { imports: [SurveyRenderer] },
      add: { imports: [StubSurveyRenderer] },
    })
  }
  const http = TestBed.inject(HttpTestingController)
  const router = TestBed.inject(Router)
  const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true)
  const navigateByUrl = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true)
  if (signedIn) {
    TestBed.inject(AuthService).load().subscribe()
    http
      .expectOne('/api/auth/token')
      .flush({ user: { id: 'u1', email: 'a@example.com', tenantId: 'org' } })
  }
  if (Object.keys(queryParams).length) {
    const map = convertToParamMap(queryParams)
    const route = TestBed.inject(ActivatedRoute)
    vi.spyOn(route, 'queryParamMap', 'get').mockReturnValue(of(map))
    vi.spyOn(route.snapshot, 'queryParamMap', 'get').mockReturnValue(map)
  }
  const fixture = TestBed.createComponent(page)
  for (const [key, value] of Object.entries(inputs)) fixture.componentRef.setInput(key, value)
  fixture.detectChanges()
  TestBed.tick()

  // Not fixture.whenStable(): it also waits for every open HTTP request, so it would block
  // while a page still has an unanswered request.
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
    else
      req.flush(
        body as object,
        method === 'DELETE' ? { status: 204, statusText: 'No Content' } : undefined,
      )
    await settle()
    return req.request
  }

  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? ''
  const survey = () =>
    fixture.debugElement.query(By.directive(StubSurveyRenderer))?.componentInstance as
      | StubSurveyRenderer
      | undefined

  /** The button or link whose trimmed text is exactly `label`. */
  const button = (label: string) => {
    const all = (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('button, a')
    const found = [...all].filter((el) => el.textContent?.trim() === label)
    if (found.length === 0) throw new Error(`No button "${label}" in: ${text()}`)
    return found
  }

  return { fixture, http, respond, settle, text, survey, button, navigate, navigateByUrl }
}
