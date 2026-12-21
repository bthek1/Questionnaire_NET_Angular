import { Component, inject, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { form, FormField, FormRoot, minLength, required } from '@angular/forms/signals'
import { AuthService } from '@shared/api/auth.service'
import { MIN_PASSWORD } from '@shared/lib/sign-in'
import { mutation } from '@shared/lib/mutation'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'
import { OrganisationSection } from './organisation-section'

@Component({
  imports: [FormField, FormRoot, ButtonDirective, FORM_FIELDS, OrganisationSection],
  template: `
    <div class="mx-auto max-w-md space-y-6">
      <h1 class="text-2xl font-semibold">Account</h1>
      @if (info.isLoading() && !info.hasValue()) {
        <div class="h-24 animate-pulse rounded-lg bg-[var(--color-muted)]"></div>
      } @else if (info.hasValue()) {
        <section
          class="space-y-2 rounded-lg border border-[var(--color-border)] bg-[var(--color-card)] p-6 text-sm shadow-sm"
        >
          <p class="font-medium">{{ info.value().email }}</p>
          @if (info.value().isEmailConfirmed) {
            <p data-testid="email-confirmed" class="text-[var(--color-muted-foreground)]">
              Email confirmed.
            </p>
          } @else {
            <p data-testid="email-unconfirmed" class="text-[var(--color-muted-foreground)]">
              Email not confirmed. Password reset codes go only to confirmed addresses.
            </p>
            @if (resend.success()) {
              <p class="text-[var(--color-muted-foreground)]">Confirmation email sent.</p>
            } @else {
              <button
                appButton
                type="button"
                variant="outline"
                size="sm"
                [disabled]="resend.pending()"
                (click)="resend.run(info.value().email).catch(noop)"
              >
                Send confirmation email
              </button>
            }
          }
        </section>
      } @else {
        <p class="text-sm text-red-600">Could not load your account.</p>
      }

      <app-organisation-section />

      <form
        class="space-y-4 rounded-lg border border-[var(--color-border)] bg-[var(--color-card)] p-6 shadow-sm"
        [formRoot]="form"
        novalidate
      >
        <h2 class="font-semibold">Change password</h2>
        <div class="space-y-1.5">
          <label appLabel for="current">Current password</label>
          <input
            appInput
            id="current"
            type="password"
            autocomplete="current-password"
            [formField]="form.current"
          />
          @if (form.current().touched() && form.current().errors()[0]; as error) {
            <p class="text-xs text-red-600">{{ error.message }}</p>
          }
        </div>
        <div class="space-y-1.5">
          <label appLabel for="new">New password</label>
          <input
            appInput
            id="new"
            type="password"
            autocomplete="new-password"
            [formField]="form.next"
          />
          @if (form.next().touched() && form.next().errors()[0]; as error) {
            <p class="text-xs text-red-600">{{ error.message }}</p>
          } @else {
            <p class="text-xs text-[var(--color-muted-foreground)]">
              At least {{ minPassword }} characters.
            </p>
          }
        </div>
        @if (change.error(); as error) {
          <p role="alert" class="text-sm text-red-600">{{ error.message }}</p>
        }
        @if (change.success()) {
          <p role="status" class="text-sm text-green-700">Password changed.</p>
        }
        <button appButton type="submit" [disabled]="change.pending()">
          {{ change.pending() ? 'Saving…' : 'Change password' }}
        </button>
      </form>
    </div>
  `,
})
export class AccountPage {
  private auth = inject(AuthService)
  protected readonly minPassword = MIN_PASSWORD
  protected readonly info = rxResource({ stream: () => this.auth.account() })
  protected readonly model = signal({ current: '', next: '' })
  protected readonly form = form(
    this.model,
    (p) => {
      required(p.current, { message: 'Enter your current password.' })
      required(p.next, { message: 'Choose a new password.' })
      minLength(p.next, MIN_PASSWORD, { message: `Use at least ${MIN_PASSWORD} characters.` })
    },
    { submission: { action: () => this.submit() } },
  )
  protected readonly change = mutation(this.auth.changePassword.bind(this.auth))
  protected readonly resend = mutation(this.auth.resendConfirmation.bind(this.auth))
  protected readonly noop = () => undefined

  private async submit() {
    const { current, next } = this.model()
    const done = await this.change.run(current, next).catch(() => null)
    // reset() also clears touched, so the emptied fields do not show required errors.
    if (done) this.form().reset({ current: '', next: '' })
    return undefined
  }
}
