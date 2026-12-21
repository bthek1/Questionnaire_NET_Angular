import { DOCUMENT, Injectable, inject } from '@angular/core'
import { AuthService } from '@shared/api/auth.service'

/**
 * Public URLs of the signed-in user's organisation, on the origin they are browsing from.
 * They hold its id and not its name, so a rename breaks no link.
 */
@Injectable({ providedIn: 'root' })
export class ShareLinks {
  private readonly origin = inject(DOCUMENT).location.origin
  private readonly user = inject(AuthService).user

  private url(path: string): string {
    return `${this.origin}/o/${this.user()?.tenantId}/${path}`
  }

  form(shareToken: string): string {
    return this.url(`take/${shareToken}`)
  }

  battery(shareToken: string): string {
    return this.url(`take-battery/${shareToken}`)
  }

  /** The list of the organisation's public forms. */
  publicPage(): string {
    return this.url('forms')
  }
}
