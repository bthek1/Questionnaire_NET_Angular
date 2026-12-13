import { Component, computed, inject, input } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { PublicService } from '@/api/public.service'

/** Below the title of a public list: whose list it is, and the way to the other one. */
@Component({
  selector: 'app-public-intro',
  imports: [RouterLink],
  host: { class: 'block space-y-1 text-sm text-[var(--color-muted-foreground)]' },
  template: `
    @if (organisation.error(); as error) {
      <p>{{ error.message }}</p>
    } @else {
      <p>
        The public {{ kind() }} of
        <span data-testid="public-name" class="font-medium">{{ name() }}</span
        >. <ng-content />
      </p>
      <p>
        <a
          [routerLink]="['/o', tenant(), other()]"
          class="text-[var(--color-primary)] underline underline-offset-2"
          >See the public {{ other() }}</a
        >
      </p>
    }
  `,
})
export class PublicIntro {
  readonly tenant = input.required<string>()
  readonly kind = input.required<'forms' | 'batteries'>()
  private api = inject(PublicService)
  protected readonly organisation = rxResource({
    params: () => this.tenant(),
    stream: ({ params }) => this.api.tenant(params),
  })
  /** The API leaves the name out while it is still an email address. */
  protected readonly name = computed(
    () => (this.organisation.hasValue() && this.organisation.value().name) || 'this organisation',
  )
  protected readonly other = computed(() => (this.kind() === 'forms' ? 'batteries' : 'forms'))
}
