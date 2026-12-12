import { inject } from '@angular/core'
import { Router, type CanActivateFn } from '@angular/router'
import { AuthService } from '@/api/auth.service'

/** Owner pages: signed out goes to /login, which brings the user back here. */
export const authGuard: CanActivateFn = (_route, state) =>
  inject(AuthService).user()
    ? true
    : inject(Router).createUrlTree(['/login'], { queryParams: { returnUrl: state.url } })

/** Login and register: a signed-in user has nothing to do there. */
export const guestGuard: CanActivateFn = () =>
  inject(AuthService).user() ? inject(Router).createUrlTree(['/form-types']) : true

/** Visitor lists: a signed-in user has their own page for the same thing. */
export const visitorGuard =
  (ownerPage: string): CanActivateFn =>
  () =>
    inject(AuthService).user() ? inject(Router).createUrlTree([ownerPage]) : true

// The backend's rule (NIST SP 800-63B): length only, no character classes.
export const MIN_PASSWORD = 12

/** Only paths inside the app, so a crafted link cannot send the user elsewhere. */
export function safeReturnUrl(url: string | undefined): string {
  return url?.startsWith('/') && !url.startsWith('//') ? url : '/form-types'
}
