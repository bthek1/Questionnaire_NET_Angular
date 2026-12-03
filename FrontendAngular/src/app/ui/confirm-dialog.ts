import { Component, input, output } from '@angular/core'
import { ButtonDirective } from './button'

@Component({
  selector: 'app-confirm-dialog',
  imports: [ButtonDirective],
  template: `<div class="fixed inset-0 z-50 flex items-center justify-center bg-black/40">
    <div
      class="w-full max-w-sm rounded-lg bg-[var(--color-card)] p-6 shadow-lg"
      role="dialog"
      aria-modal="true"
      [attr.aria-label]="title()"
    >
      <h2 class="mb-2 text-lg font-semibold">{{ title() }}</h2>
      <p class="mb-6 text-sm text-[var(--color-muted-foreground)]">
        This action cannot be undone.
      </p>
      <div class="flex justify-end gap-3">
        <button appButton variant="outline" type="button" (click)="cancelled.emit()">Cancel</button>
        <button
          appButton
          variant="destructive"
          type="button"
          [disabled]="pending()"
          (click)="confirmed.emit()"
        >
          {{ pending() ? 'Deleting…' : 'Delete' }}
        </button>
      </div>
    </div>
  </div>`,
})
export class ConfirmDialog {
  readonly title = input.required<string>()
  readonly pending = input(false)
  readonly confirmed = output()
  readonly cancelled = output()
}
