import { Component, input, output } from '@angular/core'

/** An on/off switch. The caller owns the state: it handles `toggled` and sets `checked`. */
@Component({
  selector: 'app-switch',
  host: { class: 'inline-flex' },
  template: `<button
    type="button"
    role="switch"
    class="inline-flex h-5 w-9 shrink-0 cursor-pointer items-center rounded-full p-0.5 transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--color-primary)]"
    [class]="checked() ? 'bg-[var(--color-primary)]' : 'bg-[var(--color-muted-foreground)]'"
    [attr.aria-checked]="checked()"
    [attr.aria-label]="label()"
    [attr.aria-disabled]="busy() || null"
    (click)="toggled.emit()"
  >
    <span
      class="size-4 rounded-full bg-[var(--color-card)] transition-transform"
      [class.translate-x-4]="checked()"
    ></span>
  </button>`,
})
export class Switch {
  readonly checked = input.required<boolean>()
  /** Names what the switch turns on. Keep it the same in both states. */
  readonly label = input.required<string>()
  /** A change is being saved. The button keeps its focus, so the caller ignores `toggled`. */
  readonly busy = input(false)
  readonly toggled = output()
}
