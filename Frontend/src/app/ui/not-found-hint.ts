import { Component, computed, inject, input } from '@angular/core'
import { Router, RouterLink } from '@angular/router'
import { AuthService } from '@shared/api/auth.service'

/**
 * Why a share link may not open. The API answers the same 404 for a private form as for a
 * missing one, so the page can only name both reasons.
 */
@Component({
  selector: 'app-not-found-hint',
  imports: [RouterLink],
  host: { class: 'block max-w-md text-center text-sm text-[var(--color-muted-foreground)]' },
  template: `
    The link may be invalid, or the {{ kind() }} has been removed or is private.
    @if (signedOut()) {
      If it belongs to your organisation,
      <a routerLink="/login" [queryParams]="{ returnUrl }" class="underline">sign in</a>
      to open it.
    }
  `,
})
export class NotFoundHint {
  readonly kind = input.required<'form' | 'battery'>()
  private user = inject(AuthService).user
  protected readonly signedOut = computed(() => !this.user())
  protected readonly returnUrl = inject(Router).url
}
