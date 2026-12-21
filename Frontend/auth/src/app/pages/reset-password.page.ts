import { Component, inject, input, linkedSignal } from '@angular/core'
import { email, form, FormField, FormRoot, minLength, required } from '@angular/forms/signals'
import { RouterLink } from '@angular/router'
import { AuthService } from '@shared/api/auth.service'
import { MIN_PASSWORD } from '@shared/lib/sign-in'
import { mutation } from '@shared/lib/mutation'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'

@Component({
  imports: [FormField, FormRoot, RouterLink, ButtonDirective, FORM_FIELDS],
  template: `
    <div class="space-y-6">
      <div class="space-y-1 text-center">
        <h1 class="text-2xl font-semibold">Choose a new password</h1>
        <p class="text-sm text-[var(--color-muted-foreground)]">Paste the code from the email.</p>
      </div>
      @if (reset.success()) {
        <div
          data-testid="reset-done"
          class="space-y-3 rounded-lg border border-[var(--color-border)] bg-[var(--color-card)] p-6 text-sm shadow-sm"
        >
          <p>Your password is changed.</p>
          <a appButton class="w-full" routerLink="/login" [queryParams]="{ returnUrl: returnUrl() }"
            >Sign in</a
          >
        </div>
      } @else {
        <form
          class="space-y-4 rounded-lg border border-[var(--color-border)] bg-[var(--color-card)] p-6 shadow-sm"
          [formRoot]="form"
          novalidate
        >
          <div class="space-y-1.5">
            <label appLabel for="email">Email</label>
            <input appInput id="email" type="email" autocomplete="email" [formField]="form.email" />
            @if (form.email().touched() && form.email().errors()[0]; as error) {
              <p class="text-xs text-red-600">{{ error.message }}</p>
            }
          </div>
          <div class="space-y-1.5">
            <label appLabel for="code">Reset code</label>
            <input appInput id="code" autocomplete="one-time-code" [formField]="form.code" />
            @if (form.code().touched() && form.code().errors()[0]; as error) {
              <p class="text-xs text-red-600">{{ error.message }}</p>
            }
          </div>
          <div class="space-y-1.5">
            <label appLabel for="password">New password</label>
            <input
              appInput
              id="password"
              type="password"
              autocomplete="new-password"
              [formField]="form.password"
            />
            @if (form.password().touched() && form.password().errors()[0]; as error) {
              <p class="text-xs text-red-600">{{ error.message }}</p>
            } @else {
              <p class="text-xs text-[var(--color-muted-foreground)]">
                At least {{ minPassword }} characters.
              </p>
            }
          </div>
          @if (reset.error(); as error) {
            <p role="alert" class="text-sm text-red-600">{{ error.message }}</p>
          }
          <button appButton type="submit" class="w-full" [disabled]="reset.pending()">
            {{ reset.pending() ? 'Saving…' : 'Change password' }}
          </button>
        </form>
        <p class="text-center text-sm">
          <a
            routerLink="/login"
            [queryParams]="{ returnUrl: returnUrl() }"
            class="font-medium text-[var(--color-primary)] hover:underline"
            >Back to sign in</a
          >
        </p>
      }
    </div>
  `,
})
export class ResetPasswordPage {
  /** ?email=, from the forgot password page. */
  readonly email = input<string | undefined>(undefined)
  /** ?returnUrl=, passed on to sign in. */
  readonly returnUrl = input<string | undefined>(undefined)
  private auth = inject(AuthService)
  protected readonly minPassword = MIN_PASSWORD
  protected readonly model = linkedSignal(() => ({
    email: this.email() ?? '',
    code: '',
    password: '',
  }))
  protected readonly form = form(
    this.model,
    (p) => {
      required(p.email, { message: 'Enter your email.' })
      email(p.email, { message: 'Enter a valid email address.' })
      required(p.code, { message: 'Paste the code from the email.' })
      required(p.password, { message: 'Choose a password.' })
      minLength(p.password, MIN_PASSWORD, { message: `Use at least ${MIN_PASSWORD} characters.` })
    },
    { submission: { action: () => this.submit() } },
  )
  protected readonly reset = mutation(this.auth.resetPassword.bind(this.auth))

  private async submit() {
    const { email, code, password } = this.model()
    await this.reset
      .run({ email: email.trim(), resetCode: code.trim(), newPassword: password })
      .catch(() => null)
    return undefined
  }
}
