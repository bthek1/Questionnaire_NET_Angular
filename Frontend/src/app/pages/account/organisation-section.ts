import { Component, inject, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { form, FormField, FormRoot, maxLength, required } from '@angular/forms/signals'
import { tap } from 'rxjs'
import { TenantService } from '@/api/tenant.service'
import { ShareLinks } from '@/lib/share-links'
import { mutation } from '@shared/lib/mutation'
import { ButtonDirective } from '@shared/ui/button'
import { CopyButton } from '@/ui/copy-button'
import { FORM_FIELDS } from '@shared/ui/fields'

const MAX_NAME = 256

/** The organisation on the account page: its name, a rename form and its users. */
@Component({
  selector: 'app-organisation-section',
  host: { class: 'block' },
  imports: [FormField, FormRoot, ButtonDirective, CopyButton, FORM_FIELDS],
  template: `
    <section
      class="space-y-4 rounded-lg border border-[var(--color-border)] bg-[var(--color-card)] p-6 text-sm shadow-sm"
    >
      <h2 class="text-base font-semibold">Organisation</h2>
      @if (tenant.hasValue()) {
        <p class="text-[var(--color-muted-foreground)]">
          Its users share every form type, battery type, form and answer.
        </p>
        <form class="space-y-1.5" [formRoot]="form" novalidate>
          <label appLabel for="organisation">Name</label>
          <div class="flex gap-2">
            <input appInput id="organisation" autocomplete="off" [formField]="form.name" />
            <button appButton type="submit" variant="outline" [disabled]="rename.pending()">
              {{ rename.pending() ? 'Saving…' : 'Rename' }}
            </button>
          </div>
          @if (form.name().touched() && form.name().errors()[0]; as error) {
            <p class="text-xs text-red-600">{{ error.message }}</p>
          }
          @if (rename.error(); as error) {
            <p role="alert" class="text-red-600">{{ error.message }}</p>
          }
          @if (rename.success()) {
            <p role="status" class="text-green-700">Organisation renamed.</p>
          }
        </form>
        <div class="space-y-1.5">
          <h3 class="font-medium">Public page</h3>
          <p class="text-[var(--color-muted-foreground)]">
            Everyone sees your public forms and batteries, without your organisation's name, and can
            create new ones. This link shows only yours.
          </p>
          <div class="flex items-center gap-2">
            <a
              [href]="links.publicPage()"
              data-testid="public-page"
              class="min-w-0 truncate font-mono text-xs text-[var(--color-primary)] underline"
              >{{ links.publicPage() }}</a
            >
            <app-copy-button class="shrink-0" label="Copy Link" [shareUrl]="links.publicPage()" />
          </div>
        </div>
        <div class="space-y-1.5">
          <h3 class="font-medium">Users</h3>
          <ul data-testid="organisation-users" class="space-y-1">
            @for (user of tenant.value().users; track user.id) {
              <li class="truncate" [title]="user.email">{{ user.email }}</li>
            }
          </ul>
        </div>
      } @else if (tenant.isLoading()) {
        <div class="h-24 animate-pulse rounded-lg bg-[var(--color-muted)]"></div>
      } @else {
        <p class="text-red-600">Could not load your organisation.</p>
      }
    </section>
  `,
})
export class OrganisationSection {
  private service = inject(TenantService)
  protected readonly links = inject(ShareLinks)
  protected readonly tenant = rxResource({
    stream: () => this.service.get().pipe(tap((t) => this.model.set({ name: t.name }))),
  })
  protected readonly model = signal({ name: '' })
  protected readonly form = form(
    this.model,
    (p) => {
      required(p.name, { message: 'Enter a name.' })
      maxLength(p.name, MAX_NAME, { message: `Use at most ${MAX_NAME} characters.` })
    },
    { submission: { action: () => this.submit() } },
  )
  protected readonly rename = mutation(this.service.rename.bind(this.service))

  private async submit() {
    const renamed = await this.rename.run(this.model().name).catch(() => null)
    if (renamed) this.form().reset({ name: renamed.name })
    return undefined
  }
}
