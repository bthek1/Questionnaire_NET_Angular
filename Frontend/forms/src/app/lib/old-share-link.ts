import { inject } from '@angular/core'
import { Router, type CanActivateFn } from '@angular/router'
import { catchError, map, of } from 'rxjs'
import { PublicService } from '@/api/public.service'

/**
 * /take/:token and /take-battery/:token, from before share links named their organisation.
 * Finds it and goes to the new URL. Lets the route's own page (OldLinkPage) say so when it
 * finds none.
 */
export const oldShareLink: CanActivateFn = (route) => {
  const router = inject(Router)
  const [{ path }, { path: token }] = route.url
  return inject(PublicService)
    .findShareLink(token)
    .pipe(
      map(({ tenantId }) => router.createUrlTree(['/o', tenantId, path, token])),
      catchError(() => of(true)),
    )
}
