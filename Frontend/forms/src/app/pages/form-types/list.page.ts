import { Component, inject, linkedSignal, signal } from '@angular/core'
import { RouterLink } from '@angular/router'
import { FormTypesService } from '@/api/form-types.service'
import { localDate } from '@/lib/format'
import { mutation } from '@shared/lib/mutation'
import { pagedList, TYPE_SORTS } from '@/lib/paged-list'
import { ShareLinks } from '@/lib/share-links'
import { ButtonDirective } from '@shared/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { Skeleton } from '@/ui/skeleton'
import { Switch } from '@/ui/switch'
import type { FormType } from '@/types'

@Component({
  imports: [
    RouterLink,
    ButtonDirective,
    CopyButton,
    ConfirmDialog,
    LIST_CONTROLS,
    Skeleton,
    Switch,
  ],
  templateUrl: './list.page.html',
})
export class FormTypesListPage {
  private api = inject(FormTypesService)
  protected readonly types = pagedList((query) => this.api.list(query), TYPE_SORTS)
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly localDate = localDate
  protected readonly links = inject(ShareLinks)
  protected readonly access = mutation((id: string, isPublic: boolean) =>
    this.api.update(id, { isPublic }),
  )
  // Changes made since the page was loaded. A refetch instead would move the row away under
  // the pointer when the list is ordered by last change.
  private readonly changedAccess = linkedSignal<unknown, Record<string, boolean>>({
    source: this.types.data,
    computation: () => ({}),
  })

  protected isPublic(type: FormType) {
    return this.changedAccess()[type.id] ?? type.isPublic
  }

  protected async toggleAccess(type: FormType) {
    if (this.access.pending()) return
    const before = this.isPublic(type)
    const show = (isPublic: boolean) =>
      this.changedAccess.update((changed) => ({ ...changed, [type.id]: isPublic }))
    show(!before)
    await this.access.run(type.id, !before).then(
      (saved) => show(saved.isPublic),
      () => show(before),
    )
  }

  protected async confirmDelete(id: string) {
    await this.remove.run(id)
    this.pendingDelete.set(null)
    this.types.reload()
  }
}
