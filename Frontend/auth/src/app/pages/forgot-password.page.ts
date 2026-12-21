import { Component, inject, input, signal } from '@angular/core'
import { email, form, FormField, FormRoot, required } from '@angular/forms/signals'
import { RouterLink } from '@angular/router'
import { AuthService } from '@shared/api/auth.service'
import { mutation } from '@shared/lib/mutation'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'

@Component({
  imports: [FormField, FormRoot, RouterLink, ButtonDirective, FORM_FIELDS],
  template: `
    <div class="space-y-6">
      <div class="space-y-1 text-center">
        <h1 class="text-2xl font-semibold">Reset your password</h1>
        <p class="text-sm text-[var(--color-muted-foreground)]">We send a code to your email.</p>
      </div>
      @if (send.success()) {
        <div
          data-testid="reset-sent"
          class="space-y-3 rounded-lg border border-[var(--color-border)] bg-[var(--color-card)] p-6 text-sm shadow-sm"
        >
          <p>
            If <strong>{{ model().email.trim() }}</strong> has an account with a confirmed email, a
            reset code is on its way.
          </p>
          <a
            appButton
            class="w-full"
            routerLink="/reset-password"
            [queryParams]="{ email: model().email.trim(), returnUrl: returnUrl() }"
            >Enter the code</a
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
          @if (send.error(); as error) {
            <p role="alert" class="text-sm text-red-600">{{ error.message }}</p>
          }
          <button appButton type="submit" class="w-full" [disabled]="send.pending()">
            {{ send.pending() ? 'Sending…' : 'Send code' }}
          </button>
        </form>
      }
      <p class="text-center text-sm">
        <a
          routerLink="/login"
          [queryParams]="{ returnUrl: returnUrl() }"
          class="font-medium text-[var(--color-primary)] hover:underline"
          >Back to sign in</a
        >
      </p>
    </div>
  `,
})
export class ForgotPasswordPage {
  /** ?returnUrl=, passed on so sign-in after the reset still goes there. */
  readonly returnUrl = input<string | undefined>(undefined)
  private auth = inject(AuthService)
  protected readonly model = signal({ email: '' })
  protected readonly form = form(
    this.model,
    (p) => {
      required(p.email, { message: 'Enter your email.' })
      email(p.email, { message: 'Enter a valid email address.' })
    },
    { submission: { action: () => this.submit() } },
  )
  protected readonly send = mutation(this.auth.forgotPassword.bind(this.auth))

  private async submit() {
    await this.send.run(this.model().email.trim()).catch(() => null)
    return undefined
  }
}
