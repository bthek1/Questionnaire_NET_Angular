import { provideHttpClient, withInterceptors } from '@angular/common/http'
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing'
import { TestBed } from '@angular/core/testing'
import { firstValueFrom, type Observable } from 'rxjs'
import { apiInterceptor } from './http'

export function setupHttp(): HttpTestingController {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(withInterceptors([apiInterceptor])), provideHttpClientTesting()],
  })
  return TestBed.inject(HttpTestingController)
}

// Subscribes, answers the single pending request, and returns both the request and the result.
export async function expectRequest<T>(
  http: HttpTestingController,
  call: Observable<T>,
  method: string,
  url: string,
  response: Parameters<ReturnType<HttpTestingController["expectOne"]>["flush"]>[0] = null,
) {
  const result = firstValueFrom(call)
  const req = http.expectOne({ method, url })
  req.flush(response, method === 'DELETE' ? { status: 204, statusText: 'No Content' } : undefined)
  return { req: req.request, result: await result }
}
