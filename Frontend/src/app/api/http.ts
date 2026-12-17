import { HttpErrorResponse, type HttpInterceptorFn } from '@angular/common/http'
import { computed, Injectable, InjectionToken, inject, signal } from '@angular/core'
import { type ActivatedRouteSnapshot, Router } from '@angular/router'
import { catchError, finalize, retry, switchMap, throwError, timer } from 'rxjs'
import { authGuard } from '@/lib/auth-guard'
import { AuthService } from './auth.service'

export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  factory: () => '/api',
})

interface ProblemDetails {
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

export function isNotFound(error: Error | undefined) {
  return error?.cause instanceof HttpErrorResponse && error.cause.status === 404
}

/** Requests that wait for the database of a new organisation. The app shell shows a message. */
@Injectable({ providedIn: 'root' })
export class OrganisationSetup {
  private readonly requests = signal(0)
  readonly waiting = computed(() => this.requests() > 0)

  change(by: 1 | -1) {
    this.requests.update((n) => n + by)
  }
}

const SETUP_RETRY_MS = 1000
const SETUP_RETRIES = 30

function isSettingUp(error: unknown) {
  return (
    error instanceof HttpErrorResponse &&
    error.status === 503 &&
    (error.error as ProblemDetails | null)?.type === '/problems/setting-up'
  )
}

// AuthService handles a 401 of these itself.
const SESSION_CALLS = /\/auth\/(login|logout|me|token)(\?|$)/

// The access token expired or was refused. The session behind it may still be valid.
function isTokenExpired(error: unknown) {
  return (
    error instanceof HttpErrorResponse &&
    error.status === 401 &&
    (error.error as ProblemDetails | null)?.type === '/problems/session-expired'
  )
}

// Owner pages go to login when the session ends. Public pages go on with the visitor's view.
function onOwnerPage(router: Router) {
  for (
    let route: ActivatedRouteSnapshot | null = router.routerState.snapshot.root;
    route;
    route = route.firstChild
  )
    if (route.routeConfig?.canActivate?.includes(authGuard)) return true
  return false
}

// Every failure surfaces as a plain Error with the backend's message and the response as cause.
// An expired access token is renewed once, shared by every request that failed at the same time,
// and the request is sent again. If the session has ended, an owner page goes to login, and a
// public page sends the request again as a visitor's (the server removed the token). If the auth
// side does not answer, the session stays and the error shows.
// Any other 401 while signed in means the session ended (expired, or signed out in another tab):
// forget it and go to the login page, which brings the user back.
// While a new organisation is set up, the API refuses a request before it does anything, so any
// method is safe to send again.
export const apiInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService)
  const router = inject(Router)
  const setup = inject(OrganisationSetup)
  const send = () => {
    let waiting = false
    return next(req).pipe(
      retry({
        count: SETUP_RETRIES,
        delay: (error: unknown) => {
          if (!isSettingUp(error)) return throwError(() => error)
          if (!waiting) setup.change(1)
          waiting = true
          return timer(SETUP_RETRY_MS)
        },
      }),
      finalize(() => {
        if (waiting) setup.change(-1)
      }),
    )
  }
  return send().pipe(
    catchError((error: unknown) => {
      if (!isTokenExpired(error) || SESSION_CALLS.test(req.url)) return throwError(() => error)
      return auth.renew().pipe(
        switchMap((user) => {
          if (user || !onOwnerPage(router)) return send()
          void router.navigate(['/login'], { queryParams: { returnUrl: router.url } })
          return throwError(() => error)
        }),
      )
    }),
    catchError((error: unknown) => {
      // Already mapped, by the renewal's own pass through this interceptor.
      if (error instanceof Error) return throwError(() => error)
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        auth.user() &&
        !SESSION_CALLS.test(req.url)
      ) {
        auth.expire()
        void router.navigate(['/login'], { queryParams: { returnUrl: router.url } })
      }
      const message =
        error instanceof HttpErrorResponse
          ? (problemMessage(error.error) ?? error.message)
          : 'An error occurred'
      return throwError(() => new Error(message || 'An error occurred', { cause: error }))
    }),
  )
}
