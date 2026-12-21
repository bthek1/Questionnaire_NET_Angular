import { DOCUMENT, Injectable, inject } from '@angular/core'

// The backend's rule (NIST SP 800-63B): length only, no character classes.
export const MIN_PASSWORD = 12

/** Where the auth app is served. The Forms app is everything else on the same origin. */
export const AUTH_APP = '/auth'

/**
 * A path in the Forms app, so a crafted link cannot send the user to another site, or back
 * into the sign-in pages after signing in.
 */
export function safeReturnUrl(url: string | undefined): string {
  const inAuthApp =
    url === AUTH_APP || url?.startsWith(`${AUTH_APP}/`) || url?.startsWith(`${AUTH_APP}?`)
  return url?.startsWith('/') && !url.startsWith('//') && !inAuthApp ? url : '/form-types'
}

/** A page load into the other app. The router only moves within one app. */
@Injectable({ providedIn: 'root' })
export class FullPageNavigation {
  private readonly location = inject(DOCUMENT).location

  assign(url: string) {
    this.location.assign(url)
  }
}
