import { Component, input } from '@angular/core'

@Component({
  selector: 'app-field-row',
  // Custom elements are inline by default, and parents space rows with child margins.
  host: { class: 'block' },
  template: `<div class="space-y-1">
    <p class="text-xs text-[var(--color-muted-foreground)]">{{ label() }}</p>
    <ng-content />
  </div>`,
})
export class FieldRow {
  readonly label = input.required<string>()
}
