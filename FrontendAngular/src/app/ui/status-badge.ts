import { Component, input } from '@angular/core'

// Green "done" or yellow "pending" pill used by every list page.
@Component({
  selector: 'app-status-badge',
  template: `<span
    class="inline-flex items-center rounded-full px-2.5 py-0.5 text-xs font-medium"
    [class]="done() ? 'bg-green-50 text-green-700' : 'bg-yellow-50 text-yellow-700'"
    ><ng-content /></span
  >`,
})
export class StatusBadge {
  readonly done = input.required<boolean>()
}
