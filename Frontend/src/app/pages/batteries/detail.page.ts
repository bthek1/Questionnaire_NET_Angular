import { Component, inject, input } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { BatteriesService } from '@/api/batteries.service'
import { localDateTime } from '@/lib/format'
import { ButtonDirective } from '@/ui/button'
import { CopyButton } from '@/ui/copy-button'
import { ShareLinks } from '@/lib/share-links'

const DONE = 'bg-green-100 text-green-700'
const PENDING = 'bg-yellow-100 text-yellow-700'

@Component({
  imports: [RouterLink, ButtonDirective, CopyButton],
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
  protected readonly done = DONE
  protected readonly pending = PENDING
}
