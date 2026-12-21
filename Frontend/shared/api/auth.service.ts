import { HttpClient, HttpErrorResponse } from '@angular/common/http'
import { DestroyRef, DOCUMENT, Injectable, inject, signal } from '@angular/core'
import { catchError, finalize, map, of, share, switchMap, tap, type Observable } from 'rxjs'
import type {
  AccountInfo,
  AuthConfig,
  Credentials,
  ResetPasswordRequest,
  Token,
  User,
} from './auth-types'
import { API_BASE_URL } from './http'

// Identity's 401 details for a failed login, in words a person can act on.
const LOGIN_ERRORS: Record<string, string> = {
  Failed: 'Wrong email or password.',
  LockedOut: 'Too many failed attempts. Try again in 15 minutes.',
}

// A beacon and an event stream cannot send a refused request again, so the token is renewed
// before it expires, not only after a 401.
const RENEW_BEFORE_MS = 60_000
// Also the wait before trying again when the renewal failed. A clock that runs ahead of the
// server's then cannot make it renew in a loop.
const MIN_RENEW_MS = 30_000

function isUnauthorized(error: unknown) {
  return (
    error instanceof Error && error.cause instanceof HttpErrorResponse && error.cause.status === 401
  )
}

// The session is an HttpOnly cookie that only reaches /api/auth. The rest of the API reads a
// short access token from another HttpOnly cookie, which `renew()` replaces. JavaScript sees
// neither. `user` is what the app knows about the session: set by `load()` at startup and by
// `login()`.
@Injectable({ providedIn: 'root' })
export class AuthService {
  private http = inject(HttpClient)
  private document = inject(DOCUMENT)
  private url = `${inject(API_BASE_URL)}/auth`
  private readonly current = signal<User | null>(null)
  readonly user = this.current.asReadonly()
  private renewing: Observable<User | null> | null = null
  private timer?: ReturnType<typeof setTimeout>
  private expiresAt = Number.NaN

  constructor() {
    const shown = () => {
      if (
        this.document.visibilityState === 'visible' &&
        Date.now() > this.expiresAt - RENEW_BEFORE_MS
      )
        this.renewNow()
    }
    this.document.addEventListener('visibilitychange', shown)
    inject(DestroyRef).onDestroy(() => {
      this.document.removeEventListener('visibilitychange', shown)
      clearTimeout(this.timer)
    })
  }

  /** Reads the session. Any failure, 401 included, means signed out. */
  load(): Observable<User | null> {
    return this.renew().pipe(catchError(() => of(null)))
  }

  /**
   * Gets a new access token. Null when the session has ended; an error when the auth side does
   * not answer, and then the session stays. Calls made while one runs share its request.
   */
  renew(): Observable<User | null> {
    this.renewing ??= this.http.post<Token>(`${this.url}/token`, null).pipe(
      map(({ user, expiresAt }) => {
        this.current.set(user)
        this.schedule(Date.parse(expiresAt) - RENEW_BEFORE_MS - Date.now(), Date.parse(expiresAt))
        return user
      }),
      catchError((error: unknown) => {
        if (!isUnauthorized(error)) {
          if (this.current()) this.schedule(MIN_RENEW_MS, this.expiresAt)
          throw error
        }
        this.expire()
        return of(null)
      }),
      finalize(() => (this.renewing = null)),
      share(),
    )
    return this.renewing
  }

  login(credentials: Credentials): Observable<User | null> {
    return this.http.post<void>(`${this.url}/login?useCookies=true`, credentials).pipe(
      catchError((error: Error) => {
        throw new Error(LOGIN_ERRORS[error.message] ?? error.message)
      }),
      switchMap(() => this.load()),
    )
  }

  register(credentials: Credentials): Observable<void> {
    return this.http.post<void>(`${this.url}/register`, credentials)
  }

  logout(): Observable<void> {
    return this.http.post<void>(`${this.url}/logout`, null).pipe(
      // Signed out either way: a 401 here means the session had already ended.
      catchError(() => of(undefined)),
      tap(() => this.expire()),
    )
  }

  /** Forget the session without a request, after the API answered 401. */
  expire() {
    this.current.set(null)
    clearTimeout(this.timer)
    this.expiresAt = Number.NaN
  }

  // A test that answers without `expiresAt` gets no timer.
  private schedule(delay: number, expiresAt: number) {
    clearTimeout(this.timer)
    this.expiresAt = expiresAt
    if (Number.isNaN(delay)) return
    this.timer = setTimeout(() => this.renewNow(), Math.max(delay, MIN_RENEW_MS))
  }

  // A hidden page waits until it is shown again: it has closed its event streams, and a renewal
  // every 4 minutes would keep a forgotten tab's session alive for good.
  private renewNow() {
    if (this.document.visibilityState === 'hidden' || !this.current()) return
    this.renew().subscribe({ error: () => undefined })
  }

  /** Shows the new name in the header without loading the session again. */
  tenantRenamed(tenantName: string) {
    this.current.update((user) => user && { ...user, tenantName })
  }

  /** Always succeeds: the API does not say whether the address has an account. */
  forgotPassword(email: string): Observable<void> {
    return this.http.post<void>(`${this.url}/forgotPassword`, { email })
  }

  resetPassword(request: ResetPasswordRequest): Observable<void> {
    return this.http.post<void>(`${this.url}/resetPassword`, request).pipe(
      catchError((error: Error) => {
        throw new Error(
          error.message === 'Invalid token.' ? 'That code is wrong or has expired.' : error.message,
        )
      }),
    )
  }

  account(): Observable<AccountInfo> {
    return this.http.get<AccountInfo>(`${this.url}/manage/info`)
  }

  changePassword(oldPassword: string, newPassword: string): Observable<AccountInfo> {
    return this.http
      .post<AccountInfo>(`${this.url}/manage/info`, { oldPassword, newPassword })
      .pipe(
        catchError((error: Error) => {
          throw new Error(
            error.message === 'Incorrect password.'
              ? 'Your current password is wrong.'
              : error.message,
          )
        }),
      )
  }

  resendConfirmation(email: string): Observable<void> {
    return this.http.post<void>(`${this.url}/resendConfirmationEmail`, { email })
  }

  config(): Observable<AuthConfig> {
    return this.http.get<AuthConfig>(`${this.url}/config`)
  }

  allowsRegistration(): Observable<boolean> {
    return this.config().pipe(
      map((c) => c.allowRegistration),
      catchError(() => of(false)),
    )
  }
}
