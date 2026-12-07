import { provideHttpClient } from '@angular/common/http'
import { provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { Router, provideRouter, withComponentInputBinding } from '@angular/router'
import { RouterTestingHarness } from '@angular/router/testing'
import { routes } from './app.routes'
import { NewBatteryPage } from './pages/batteries/new.page'
import { NewBatteryTypePage } from './pages/battery-types/new.page'
import { NotFoundPage } from './pages/not-found.page'
import { NewFormTypePage } from './pages/form-types/new.page'
import { ShareLinksPage } from './pages/form-types/share.page'
import { NewFormPage } from './pages/forms/new.page'
import { FormViewPage } from './pages/forms/view.page'
import { ReplayPage } from './pages/forms/replay.page'

// Pages request data when they load. Those requests stay unanswered, because these tests
// check only where the router ends up.
async function landOn(url: string) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter(routes, withComponentInputBinding()),
      provideHttpClient(),
      provideHttpClientTesting(),
    ],
  })
  const harness = await RouterTestingHarness.create()
  await harness.navigateByUrl(url)
  return {
    url: TestBed.inject(Router).url,
    page: harness.routeDebugElement?.componentInstance as unknown,
    text: harness.routeNativeElement?.textContent ?? '',
  }
}

describe('app routes', () => {
  it.each([
    ['/', '/form-types'],
    ['/forms/q1', '/forms/q1/results'],
    ['/forms/q1/r9', '/forms/q1/results'],
  ])('redirects %s to %s', async (from, to) => {
    expect((await landOn(from)).url).toBe(to)
  })

  // A literal segment must win over the :id route next to it.
  it.each([
    ['/form-types/new', NewFormTypePage],
    ['/form-types/share', ShareLinksPage],
    ['/forms/new', NewFormPage],
    ['/forms/q1/view', FormViewPage],
    ['/forms/q1/replay', ReplayPage],
    ['/battery-types/new', NewBatteryTypePage],
    ['/batteries/new', NewBatteryPage],
  ])('opens %s on its own page', async (url, page) => {
    const landed = await landOn(url)
    expect(landed.url).toBe(url)
    expect(landed.page).toBeInstanceOf(page)
  })

  it('shows Not Found for an unknown URL', async () => {
    const landed = await landOn('/no/such/page')
    expect(landed.page).toBeInstanceOf(NotFoundPage)
    expect(landed.text).toContain('Not Found')
  })
})
