import { Component, computed, input } from '@angular/core'
import type { FormStatus } from '@/lib/form-status'

const TONE: Record<FormStatus, string> = {
  pending: 'bg-yellow-50 text-yellow-700',
  in_progress: 'bg-blue-50 text-blue-700',
  submitted: 'bg-green-50 text-green-700',
}

// Status pill used by every list page: pass `status`, or `done` for a two-state pill.
@Component({
  selector: 'app-status-badge',
  template: `<span
    class="inline-flex items-center whitespace-nowrap rounded-full px-2.5 py-0.5 text-xs font-medium"
    [class]="tone()"
    ><ng-content
  /></span>`,
})
export class StatusBadge {
  readonly done = input(false)
  readonly status = input<FormStatus>()
  protected readonly tone = computed(
    () => TONE[this.status() ?? (this.done() ? 'submitted' : 'pending')],
  )
}
