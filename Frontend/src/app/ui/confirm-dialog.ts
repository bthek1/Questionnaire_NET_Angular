import { Component, input, output } from '@angular/core'
import { ButtonDirective } from '@shared/ui/button'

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
        {{ message() }}
      </p>
      <div class="flex justify-end gap-3">
        <button appButton variant="outline" type="button" (click)="cancelled.emit()">Cancel</button>
        <button
          appButton
          [variant]="variant()"
          type="button"
          [disabled]="pending()"
          (click)="confirmed.emit()"
        >
          {{ pending() ? pendingLabel() : confirmLabel() }}
        </button>
      </div>
    </div>
  </div>`,
})
export class ConfirmDialog {
  readonly title = input.required<string>()
  readonly message = input('This action cannot be undone.')
  readonly confirmLabel = input('Delete')
  readonly pendingLabel = input('Deleting…')
  readonly variant = input<'default' | 'destructive'>('destructive')
  readonly pending = input(false)
  readonly confirmed = output()
  readonly cancelled = output()
}
