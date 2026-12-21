import { inject } from '@angular/core'
import { Router, type CanActivateFn, type CanMatchFn } from '@angular/router'
import { AuthService } from '@shared/api/auth.service'
import { AUTH_APP, FullPageNavigation } from '@shared/lib/sign-in'

/** Owner pages: signed out goes to /login, which brings the user back here. */
export const authGuard: CanActivateFn = (_route, state) =>
  inject(AuthService).user()
    ? true
    : inject(Router).createUrlTree(['/login'], { queryParams: { returnUrl: state.url } })

/** Leaves for the same path in the auth app, query included, with a page load. */
export const leaveForAuthApp: CanActivateFn = (_route, state) => {
  inject(FullPageNavigation).assign(AUTH_APP + state.url)
  return false
}

/** For a URL that shows a visitor another page than the owner. */
export const signedOut: CanMatchFn = () => !inject(AuthService).user()
