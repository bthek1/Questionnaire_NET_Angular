import { Component, input } from '@angular/core'

@Component({
  selector: 'app-field-row',
  template: `<div class="space-y-1">
    <p class="text-xs text-[var(--color-muted-foreground)]">{{ label() }}</p>
    <ng-content />
  </div>`,
})
export class FieldRow {
  readonly label = input.required<string>()
}
