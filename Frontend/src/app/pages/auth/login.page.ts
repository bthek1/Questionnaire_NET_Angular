import { Component, inject, input, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { email, form, FormField, FormRoot, required } from '@angular/forms/signals'
import { Router, RouterLink } from '@angular/router'
import { AuthService } from '@/api/auth.service'
import { safeReturnUrl } from '@/lib/auth-guard'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'

@Component({
  imports: [FormField, FormRoot, RouterLink, ButtonDirective, FORM_FIELDS],
  template: `
    <div class="mx-auto max-w-sm space-y-6 pt-4 sm:pt-10">
      <div class="space-y-1 text-center">
        <h1 class="text-2xl font-semibold">Sign in</h1>
        <p class="text-sm text-[var(--color-muted-foreground)]">Build, share and score forms.</p>
      </div>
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
          <div class="flex items-baseline justify-between">
            <label appLabel for="password">Password</label>
            <a
              routerLink="/forgot-password"
              class="text-xs text-[var(--color-primary)] hover:underline"
              >Forgot password?</a
            >
          </div>
          <input
            appInput
            id="password"
            type="password"
            autocomplete="current-password"
            [formField]="form.password"
          />
          @if (form.password().touched() && form.password().errors()[0]; as error) {
            <p class="text-xs text-red-600">{{ error.message }}</p>
          }
        </div>
        @if (login.error(); as error) {
          <p role="alert" class="text-sm text-red-600">{{ error.message }}</p>
        }
        <button appButton type="submit" class="w-full" [disabled]="login.pending()">
          {{ login.pending() ? 'Signing in…' : 'Sign in' }}
        </button>
      </form>
      @if (allowRegistration.value()) {
        <p class="text-center text-sm text-[var(--color-muted-foreground)]">
          No account?
          <a
            routerLink="/register"
            [queryParams]="{ returnUrl: returnUrl() }"
            class="font-medium text-[var(--color-primary)] hover:underline"
            >Create one</a
          >
        </p>
      }
      <p class="text-center text-sm text-[var(--color-muted-foreground)]">
        Just here to fill in a form? Use the link you were given, or
        <a routerLink="/organisations" class="text-[var(--color-primary)] hover:underline"
          >browse the public forms</a
        >.
      </p>
    </div>
  `,
})
export class LoginPage {
  /** ?returnUrl=, set by the auth guard. */
  readonly returnUrl = input<string | undefined>(undefined)
  private auth = inject(AuthService)
  private router = inject(Router)
  protected readonly allowRegistration = rxResource({
    stream: () => this.auth.allowsRegistration(),
  })
  protected readonly model = signal({ email: '', password: '' })
  protected readonly form = form(
    this.model,
    (p) => {
      required(p.email, { message: 'Enter your email.' })
      email(p.email, { message: 'Enter a valid email address.' })
      required(p.password, { message: 'Enter your password.' })
    },
    { submission: { action: () => this.submit() } },
  )
  protected readonly login = mutation(this.auth.login.bind(this.auth))

  private async submit() {
    const { email, password } = this.model()
    const user = await this.login.run({ email: email.trim(), password }).catch(() => null)
    if (user) await this.router.navigateByUrl(safeReturnUrl(this.returnUrl()))
    return undefined
  }
}
