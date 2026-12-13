import { Component, inject, signal } from '@angular/core'
import { RouterLink } from '@angular/router'
import { FormTypesService } from '@/api/form-types.service'
import { localDate } from '@/lib/format'
import { mutation } from '@/lib/mutation'
import { pagedList, TYPE_SORTS } from '@/lib/paged-list'
import { ButtonDirective } from '@/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { PrivateBadge } from '@/ui/private-badge'
import { Skeleton } from '@/ui/skeleton'

@Component({
  imports: [
    RouterLink,
    ButtonDirective,
    CopyButton,
    ConfirmDialog,
    LIST_CONTROLS,
    PrivateBadge,
    Skeleton,
  ],
  templateUrl: './list.page.html',
})
export class FormTypesListPage {
  private api = inject(FormTypesService)
  protected readonly types = pagedList((query) => this.api.list(query), TYPE_SORTS)
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly localDate = localDate

  protected async confirmDelete(id: string) {
    await this.remove.run(id)
    this.pendingDelete.set(null)
    this.types.reload()
  }
}
