import { Component, inject, signal } from '@angular/core'
import { RouterLink } from '@angular/router'
import { BatteryTypesService } from '@/api/battery-types.service'
import { localDate } from '@/lib/format'
import { mutation } from '@shared/lib/mutation'
import { pagedList, TYPE_SORTS } from '@/lib/paged-list'
import { ButtonDirective } from '@shared/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { Skeleton } from '@/ui/skeleton'

@Component({
  imports: [RouterLink, ButtonDirective, ConfirmDialog, LIST_CONTROLS, Skeleton],
  templateUrl: './list.page.html',
})
export class BatteryTypesListPage {
  private api = inject(BatteryTypesService)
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
