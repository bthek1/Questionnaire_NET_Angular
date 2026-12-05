import { DOCUMENT, Injectable, inject } from '@angular/core'

/** Public respondent URLs, built on the origin the owner is browsing from. */
@Injectable({ providedIn: 'root' })
export class ShareLinks {
  private readonly origin = inject(DOCUMENT).location.origin

  form(shareToken: string): string {
    return `${this.origin}/take/${shareToken}`
  }

  battery(shareToken: string): string {
    return `${this.origin}/take-battery/${shareToken}`
  }
}
