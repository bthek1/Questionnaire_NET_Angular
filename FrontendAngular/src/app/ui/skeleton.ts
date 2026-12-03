import { Component, input } from '@angular/core'

// Pulsing placeholder rows shown while a list loads.
@Component({
  selector: 'app-skeleton',
  template: `<div class="space-y-3">
    @for (row of rows(); track $index) {
      <div class="animate-pulse rounded-lg bg-[var(--color-muted)]" [class]="height()"></div>
    }
  </div>`,
})
export class Skeleton {
  readonly count = input(3)
  readonly height = input('h-16')
  protected rows() {
    return Array.from({ length: this.count() })
  }
}
