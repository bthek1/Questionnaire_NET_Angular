import { Component, computed, inject, input, signal } from '@angular/core'
import { RouterLink } from '@angular/router'
import { BatteriesService } from '@/api/batteries.service'
import { AuthService } from '@shared/api/auth.service'
import { isNotFound } from '@/api/http'
import { PublicService, type ShareLink } from '@/api/public.service'
import { CreatedInstances } from '@/lib/created-instances'
import { localDate } from '@/lib/format'
import { mutation } from '@shared/lib/mutation'
import { BATTERY_SORTS, pagedList } from '@/lib/paged-list'
import { ButtonDirective } from '@shared/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { PrivateBadge } from '@/ui/private-badge'
import { Skeleton } from '@/ui/skeleton'
import { ShareLinks } from '@/lib/share-links'
import { BATTERY_STATUS_LABEL, batteryStatus } from '@/lib/form-status'
import { StatusBadge } from '@/ui/status-badge'
import { PublicIntro } from '@/pages/instances/public-intro'
import { RenameInstance } from '@/pages/instances/rename-instance'
import type { Battery } from '@/types'

/** Like FormsListPage, for batteries. */
@Component({
  imports: [
    RouterLink,
    ButtonDirective,
    ConfirmDialog,
    CopyButton,
    LIST_CONTROLS,
    PrivateBadge,
    PublicIntro,
    RenameInstance,
    Skeleton,
    StatusBadge,
  ],
  templateUrl: './list.page.html',
})
export class BatteriesListPage {
  /** Set on the public page, /o/:tenant/batteries. */
  readonly tenant = input<string>()
  private user = inject(AuthService).user
  /** Public rows and visitor actions: on a public page, and everywhere without a session. */
  protected readonly visitor = computed(() => !!this.tenant() || !this.user())
  private api = inject(BatteriesService)
  private publicApi = inject(PublicService)
  private created = inject(CreatedInstances)
  protected readonly batteries = pagedList((query) => {
    return this.visitor()
      ? this.publicApi.listBatteries(this.tenant(), query)
      : this.api.list(query)
  }, BATTERY_SORTS)
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly renaming = signal<(ShareLink & { name: string }) | null>(null)
  protected readonly localDate = localDate
  protected readonly links = inject(ShareLinks)
  protected readonly batteryStatus = batteryStatus
  protected readonly statusLabel = BATTERY_STATUS_LABEL

  /** A link to an organisation that does not exist: nothing on the page can work. */
  protected readonly unknownTenant = computed(
    () => !!this.tenant() && isNotFound(this.batteries.error()),
  )

  protected readonly newLink = computed(() =>
    this.tenant() ? `/o/${this.tenant()}/batteries/new` : '/batteries/new',
  )

  /** A visitor's key to a battery this browser created, while it can still change. */
  protected token(battery: Battery) {
    return battery.isComplete ? undefined : this.created.token(battery.id)
  }

  protected submitted(battery: Battery) {
    return battery.forms.filter((f) => f.submittedAt).length
  }

  protected async confirmDelete(id: string) {
    await this.remove.run(id)
    this.pendingDelete.set(null)
    this.batteries.reload()
  }
}
