import { Component, inject, input } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { BatteriesService } from '@/api/batteries.service'
import { localDateTime } from '@/lib/format'
import { ButtonDirective } from '@shared/ui/button'
import { CopyButton } from '@/ui/copy-button'
import { PrivateBadge } from '@/ui/private-badge'
import { ShareLinks } from '@/lib/share-links'
import { FORM_STATUS_LABEL, batteryStatus, formStatus } from '@/lib/form-status'
import { StatusBadge } from '@/ui/status-badge'

@Component({
  imports: [RouterLink, ButtonDirective, CopyButton, PrivateBadge, StatusBadge],
  templateUrl: './detail.page.html',
})
export class BatteryDetailPage {
  readonly id = input.required<string>()
  private api = inject(BatteriesService)
  protected readonly battery = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  })
  protected readonly links = inject(ShareLinks)
  protected readonly localDateTime = localDateTime
  protected readonly formStatus = formStatus
  protected readonly batteryStatus = batteryStatus
  protected readonly statusLabel = FORM_STATUS_LABEL
}
