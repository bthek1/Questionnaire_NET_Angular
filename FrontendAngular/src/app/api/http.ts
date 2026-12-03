import { HttpErrorResponse, type HttpInterceptorFn } from '@angular/common/http'
import { InjectionToken } from '@angular/core'
import { catchError, throwError } from 'rxjs'

export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  factory: () => '/api',
})

// Same contract as the React Axios interceptors: Bearer token from localStorage,
// and every failure surfaces as a plain Error with the backend's message.
export const apiInterceptor: HttpInterceptorFn = (req, next) => {
  const token = localStorage.getItem('access_token')
  const authed = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req
  return next(authed).pipe(
    catchError((error: unknown) => {
      const message =
        error instanceof HttpErrorResponse
          ? (error.error?.message ?? error.message)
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
