---
description: "Use when creating or modifying UI primitives in Frontend/shared/ui/ or Frontend/forms/src/app/ui/. Covers CVA variants on attribute directives, class merging with cn(), and Tailwind v4 CSS variable theming."
applyTo: "Frontend/shared/ui/**,Frontend/forms/src/app/ui/**"
---

# UI primitives

Primitives both apps use live in `Frontend/shared/ui/`; Forms-only components in `Frontend/forms/src/app/ui/`. Use [`button.ts`](../../Frontend/shared/ui/button.ts) as the reference.

## Attribute directives, not wrapper components

Style native elements with a directive: `button[appButton]`, `a[appButton]`, `input[appInput]`, `textarea[appTextarea]`, `label[appLabel]`. The element keeps its native semantics (forms, links, focus), and one directive covers both `<button>` and `<a>`, so no `asChild` is needed.

```ts
@Directive({ selector: 'button[appButton], a[appButton]', host: { '[class]': 'classes()' } })
export class ButtonDirective {
  readonly variant = input<ButtonVariants['variant']>('default')
  readonly size = input<ButtonVariants['size']>('default')
  readonly userClass = input('', { alias: 'class' })
  protected readonly classes = computed(() =>
    cn(buttonVariants({ variant: this.variant(), size: this.size() }), this.userClass()),
  )
}
```

- Define variants with `cva()` and export them (`buttonVariants`).
- Take the caller's classes through an input aliased `class`, and merge them last with `cn()` from `@shared/lib/utils`. Tailwind conflicts then resolve in the caller's favour.
- Callers write plain `class="..."`. A `[class]` binding on the same element also reaches the input.
- ESLint allows the `class` alias only under `forms/src/app/ui/**` (`no-input-rename` is off there).

## Components

Use a component only when the primitive owns markup (`copy-button`, `confirm-dialog`, `skeleton`, `status-badge`, `switch`). Component hosts are inline: give the host `class: 'block'` when it sits in a `space-y-*` parent.

`confirm-dialog` defaults to a delete: "This action cannot be undone.", `Delete`, `Deleting…`, red button. For anything else pass `message`, `confirmLabel`, `pendingLabel` and `variant="default"`.

`status-badge` sets only the colour; the caller projects the label. Pass `[status]` (`FormStatus` from `lib/form-status.ts`: yellow pending, blue in progress, green submitted) or the older two-state `[done]`. The pill never wraps, because table columns get narrow.

`app-switch` is an on/off switch. It holds no state: pass `[checked]`, handle `(toggled)`, and ignore `toggled` while `[busy]`. Its `[label]` stays the same in both states.

`private-badge` marks a form or battery that only the own organisation can open. Show it to owners only: a visitor never gets a private row. `not-found-hint` is the text under "not found" on the take pages. Both reasons stay in it, because the API answers the same 404 for a private form as for a missing one.

## Theming (Tailwind v4)

Use the CSS variables from the `@theme` block in `Frontend/forms/src/styles.css` for themed colours:

```ts
'bg-[var(--color-primary)] text-[var(--color-primary-foreground)]' // yes
'bg-blue-600 text-white' // no: bypasses the theme
```

Tokens: `--color-primary`, `--color-primary-foreground`, `--color-muted`, `--color-muted-foreground`, `--color-border`, `--color-background`, `--color-foreground`, `--color-card`, `--color-card-foreground`, `--color-destructive`, `--color-destructive-foreground`, `--color-navbar`, `--color-footer`, `--color-footer-foreground`.

## Checklist

- [ ] Variants in `cva()`, classes merged with `cn()`, caller classes last
- [ ] Themed colours use `var(--color-*)`
- [ ] A `*.spec.ts` next to the file when the primitive has behaviour
