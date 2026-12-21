import { HttpErrorResponse, type HttpInterceptorFn } from '@angular/common/http'
import { InjectionToken } from '@angular/core'
import { catchError, throwError } from 'rxjs'

export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  factory: () => '/api',
})

export interface ProblemDetails {
  type?: string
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

/** Every failure surfaces as a plain Error with the backend's message and the response as cause. */
export function asError(error: unknown): Error {
  if (error instanceof Error) return error
  const message =
    error instanceof HttpErrorResponse
      ? (problemMessage(error.error) ?? error.message)
      : 'An error occurred'
  return new Error(message || 'An error occurred', { cause: error })
}

/** The auth app's interceptor: messages only. The Forms app adds token renewal and sign-in. */
export const problemInterceptor: HttpInterceptorFn = (req, next) =>
  next(req).pipe(catchError((error: unknown) => throwError(() => asError(error))))
