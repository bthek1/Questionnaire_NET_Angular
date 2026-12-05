import { HttpErrorResponse, type HttpInterceptorFn } from '@angular/common/http'
import { InjectionToken } from '@angular/core'
import { catchError, throwError } from 'rxjs'

export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  factory: () => '/api',
})

interface ProblemDetails {
  detail?: string
  errors?: Record<string, string[]>
}

// The backend sends RFC 9457 problems: "detail" for most errors, and an
// "errors" map of field name to messages for a validation problem. Each
// message already names its field ("The Title field is required.").
export function problemMessage(body: unknown): string | undefined {
  const problem = (body ?? {}) as ProblemDetails
  if (typeof problem.detail === 'string' && problem.detail) return problem.detail
  return Object.values(problem.errors ?? {}).find((messages) => messages?.length)?.[0]
}

// Bearer token from localStorage, and every failure surfaces as a plain Error with the backend's message.
export const apiInterceptor: HttpInterceptorFn = (req, next) => {
  const token = localStorage.getItem('access_token')
  const authed = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req
  return next(authed).pipe(
    catchError((error: unknown) => {
      const message =
        error instanceof HttpErrorResponse
          ? (problemMessage(error.error) ?? error.message)
          : error instanceof Error
            ? error.message
            : 'An error occurred'
      return throwError(() => new Error(message || 'An error occurred'))
    }),
  )
}

// DRF list endpoints may be paginated ({ results }) or plain arrays.
export function unwrapList<T>(data: T[] | { results: T[] }): T[] {
  return Array.isArray(data) ? data : data.results
}
