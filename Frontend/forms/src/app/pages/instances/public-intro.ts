import { Component, computed, input } from '@angular/core'
import { RouterLink } from '@angular/router'

/** Below the title of a public list: whose list it is, and the way to the other one. */
@Component({
  selector: 'app-public-intro',
  imports: [RouterLink],
  host: { class: 'block space-y-1 text-sm text-[var(--color-muted-foreground)]' },
  template: `
    @if (unknown()) {
      <p>Organisation not found.</p>
    } @else {
      <p>
        @if (tenant(); as tenant) {
          The public {{ kind() }} of organisation
          <span data-testid="public-tenant" class="font-mono text-xs break-all">{{ tenant }}</span
          >.
        }
        <ng-content />
      </p>
      <p>
        <a
          [routerLink]="tenant() ? ['/o', tenant(), other()] : ['/', other()]"
          class="text-[var(--color-primary)] underline underline-offset-2"
          >See the public {{ other() }}</a
        >
      </p>
    }
  `,
})
export class PublicIntro {
  /** Not set when the list holds every organisation. */
  readonly tenant = input<string>()
  readonly kind = input.required<'forms' | 'batteries'>()
  /** The organisation does not exist. */
  readonly unknown = input(false)
  protected readonly other = computed(() => (this.kind() === 'forms' ? 'batteries' : 'forms'))
}
