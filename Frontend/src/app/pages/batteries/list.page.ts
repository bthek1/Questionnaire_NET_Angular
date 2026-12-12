import { Component, inject, signal } from '@angular/core'
import { RouterLink } from '@angular/router'
import { BatteriesService } from '@/api/batteries.service'
import { localDate } from '@/lib/format'
import { mutation } from '@/lib/mutation'
import { BATTERY_SORTS, pagedList } from '@/lib/paged-list'
import { ButtonDirective } from '@/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { Skeleton } from '@/ui/skeleton'
import { ShareLinks } from '@/lib/share-links'
import { BATTERY_STATUS_LABEL, batteryStatus } from '@/lib/form-status'
import { StatusBadge } from '@/ui/status-badge'

@Component({
  imports: [
    RouterLink,
    ButtonDirective,
    ConfirmDialog,
    CopyButton,
    LIST_CONTROLS,
    Skeleton,
    StatusBadge,
  ],
  templateUrl: './list.page.html',
})
export class BatteriesListPage {
  private api = inject(BatteriesService)
  protected readonly batteries = pagedList((query) => this.api.list(query), BATTERY_SORTS)
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly localDate = localDate
  protected readonly links = inject(ShareLinks)
  protected readonly batteryStatus = batteryStatus
  protected readonly statusLabel = BATTERY_STATUS_LABEL

  protected async confirmDelete(id: string) {
    await this.remove.run(id)
    this.pendingDelete.set(null)
    this.batteries.reload()
  }
}
