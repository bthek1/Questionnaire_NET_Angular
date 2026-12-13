import { HttpErrorResponse, type HttpInterceptorFn } from '@angular/common/http'
import { InjectionToken, inject } from '@angular/core'
import { Router } from '@angular/router'
import { catchError, throwError } from 'rxjs'
import { AuthService } from './auth.service'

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

export function isNotFound(error: Error | undefined) {
  return error?.cause instanceof HttpErrorResponse && error.cause.status === 404
}

// Every failure surfaces as a plain Error with the backend's message and the response as cause.
// A 401 while signed in means the session ended (expired, or signed out in
// another tab): forget it and go to the login page, which brings the user back.
export const apiInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService)
  const router = inject(Router)
  return next(req).pipe(
    catchError((error: unknown) => {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        auth.user() &&
        !req.url.includes('/auth/')
      ) {
        auth.expire()
        void router.navigate(['/login'], { queryParams: { returnUrl: router.url } })
      }
      const message =
        error instanceof HttpErrorResponse
          ? (problemMessage(error.error) ?? error.message)
          : error instanceof Error
            ? error.message
            : 'An error occurred'
      return throwError(() => new Error(message || 'An error occurred', { cause: error }))
    }),
  )
}
