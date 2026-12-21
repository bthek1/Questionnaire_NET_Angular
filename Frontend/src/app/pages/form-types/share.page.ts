import { Component, inject } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { FormTypesService } from '@/api/form-types.service'
import { ButtonDirective } from '@shared/ui/button'
import { CopyButton } from '@/ui/copy-button'
import { Skeleton } from '@/ui/skeleton'
import { ShareLinks } from '@/lib/share-links'

// Known bug: the links use the type id, but
// /take/ expects an instance share token, so they open "not found".
@Component({
  imports: [RouterLink, ButtonDirective, CopyButton, Skeleton],
  templateUrl: './share.page.html',
})
export class ShareLinksPage {
  private api = inject(FormTypesService)
  protected readonly types = rxResource({ stream: () => this.api.options() })
  protected readonly links = inject(ShareLinks)
}
