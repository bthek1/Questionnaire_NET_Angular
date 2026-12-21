import { Component, inject, input, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { email, form, FormField, FormRoot, minLength, required } from '@angular/forms/signals'
import { RouterLink } from '@angular/router'
import { switchMap } from 'rxjs'
import { AuthService } from '@shared/api/auth.service'
import { FullPageNavigation, MIN_PASSWORD, safeReturnUrl } from '@shared/lib/sign-in'
import { mutation } from '@shared/lib/mutation'
import type { Credentials } from '@shared/api/auth-types'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'

@Component({
  imports: [FormField, FormRoot, RouterLink, ButtonDirective, FORM_FIELDS],
  template: `
    <div class="space-y-6">
      <div class="space-y-1 text-center">
        <h1 class="text-2xl font-semibold">Create an account</h1>
        <p class="text-sm text-[var(--color-muted-foreground)]">
          Your forms stay private to your organisation.
        </p>
      </div>
      @if (allowRegistration.isLoading()) {
        <div class="h-64 animate-pulse rounded-lg bg-[var(--color-muted)]"></div>
      } @else if (!allowRegistration.value()) {
        <p
          data-testid="registration-off"
          class="rounded-lg border border-[var(--color-border)] bg-[var(--color-card)] p-6 text-center text-sm"
        >
          Registration is turned off. Ask an administrator for an account.
        </p>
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
            <label appLabel for="password">Password</label>
            <input
              appInput
              id="password"
              type="password"
              autocomplete="new-password"
              aria-describedby="password-hint"
              [formField]="form.password"
            />
            @if (form.password().touched() && form.password().errors()[0]; as error) {
              <p class="text-xs text-red-600">{{ error.message }}</p>
            } @else {
              <p id="password-hint" class="text-xs text-[var(--color-muted-foreground)]">
                At least {{ minPassword }} characters. A few words are easy to remember.
              </p>
            }
          </div>
          @if (register.error(); as error) {
            <p role="alert" class="text-sm text-red-600">{{ error.message }}</p>
          }
          <button appButton type="submit" class="w-full" [disabled]="register.pending()">
            {{ register.pending() ? 'Creating account…' : 'Create account' }}
          </button>
        </form>
      }
      <p class="text-center text-sm text-[var(--color-muted-foreground)]">
        Have an account?
        <a
          routerLink="/login"
          [queryParams]="{ returnUrl: returnUrl() }"
          class="font-medium text-[var(--color-primary)] hover:underline"
          >Sign in</a
        >
      </p>
    </div>
  `,
})
export class RegisterPage {
  readonly returnUrl = input<string | undefined>(undefined)
  private auth = inject(AuthService)
  private nav = inject(FullPageNavigation)
  protected readonly minPassword = MIN_PASSWORD
  protected readonly allowRegistration = rxResource({
    stream: () => this.auth.allowsRegistration(),
  })
  protected readonly model = signal({ email: '', password: '' })
  protected readonly form = form(
    this.model,
    (p) => {
      required(p.email, { message: 'Enter your email.' })
      email(p.email, { message: 'Enter a valid email address.' })
      required(p.password, { message: 'Choose a password.' })
      minLength(p.password, MIN_PASSWORD, { message: `Use at least ${MIN_PASSWORD} characters.` })
    },
    { submission: { action: () => this.submit() } },
  )
  // Register, then sign in with the same details.
  protected readonly register = mutation((credentials: Credentials) =>
    this.auth.register(credentials).pipe(switchMap(() => this.auth.login(credentials))),
  )

  private async submit() {
    const { email, password } = this.model()
    const user = await this.register.run({ email: email.trim(), password }).catch(() => null)
    // The return URL is a page of the Forms app, so it is a page load, not a route.
    if (user) this.nav.assign(safeReturnUrl(this.returnUrl()))
    return undefined
  }
}
