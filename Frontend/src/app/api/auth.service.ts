import { HttpClient } from '@angular/common/http'
import { Injectable, inject, signal } from '@angular/core'
import { catchError, map, of, switchMap, tap, type Observable } from 'rxjs'
import type { AccountInfo, AuthConfig, Credentials, ResetPasswordRequest, User } from '@/types'
import { API_BASE_URL } from './http'

// Identity's 401 details for a failed login, in words a person can act on.
const LOGIN_ERRORS: Record<string, string> = {
  Failed: 'Wrong email or password.',
  LockedOut: 'Too many failed attempts. Try again in 15 minutes.',
}

// The session is an HttpOnly cookie, so JavaScript never sees a token. `user` is
// what the app knows about it: set by `load()` at startup and by `login()`.
@Injectable({ providedIn: 'root' })
export class AuthService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/auth`
  private readonly current = signal<User | null>(null)
  readonly user = this.current.asReadonly()

  /** Reads the session. Any failure, 401 included, means signed out. */
  load(): Observable<User | null> {
    return this.http.get<User>(`${this.url}/me`).pipe(
      catchError(() => of(null)),
      tap((user) => this.current.set(user)),
    )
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
      tap(() => this.current.set(null)),
    )
  }

  /** Forget the session without a request, after the API answered 401. */
  expire() {
    this.current.set(null)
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
