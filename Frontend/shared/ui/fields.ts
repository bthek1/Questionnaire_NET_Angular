import { Directive, computed, input } from '@angular/core'
import { cn } from '../lib/utils'

const FIELD =
  'w-full rounded border border-[var(--color-border)] bg-[var(--color-background)] px-3 py-2 text-sm shadow-sm transition-colors placeholder:text-[var(--color-muted-foreground)] focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-[var(--color-primary)] disabled:cursor-not-allowed disabled:opacity-50'

@Directive({ selector: 'input[appInput]', host: { '[class]': 'classes()' } })
export class InputDirective {
  readonly userClass = input('', { alias: 'class' })
  protected readonly classes = computed(() => cn('flex h-9', FIELD, this.userClass()))
}

@Directive({ selector: 'textarea[appTextarea]', host: { '[class]': 'classes()' } })
export class TextareaDirective {
  readonly userClass = input('', { alias: 'class' })
  protected readonly classes = computed(() => cn('flex min-h-[80px]', FIELD, this.userClass()))
}

@Directive({ selector: 'label[appLabel]', host: { '[class]': 'classes()' } })
export class LabelDirective {
  readonly userClass = input('', { alias: 'class' })
  protected readonly classes = computed(() =>
    cn(
      'text-sm font-medium leading-none peer-disabled:cursor-not-allowed peer-disabled:opacity-70',
      this.userClass(),
    ),
  )
}

export const FORM_FIELDS = [InputDirective, TextareaDirective, LabelDirective] as const
