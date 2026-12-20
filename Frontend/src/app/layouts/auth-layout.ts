import { Component } from '@angular/core'
import { RouterLink, RouterOutlet } from '@angular/router'

/** Sign in, create an account and reset a password: one flow, without the app's sidebar. */
@Component({
  selector: 'app-auth-layout',
  imports: [RouterOutlet, RouterLink],
  template: `
    <div class="flex min-h-dvh flex-col">
      <header class="flex h-16 items-center justify-between gap-4 px-4 sm:px-6">
        <a routerLink="/" class="shrink-0" data-testid="auth-logo"
          ><img src="logo.svg" alt="Inform" class="h-9 w-auto"
        /></a>
        <a
          routerLink="/forms"
          class="text-sm text-[var(--color-muted-foreground)] hover:text-[var(--color-primary)] hover:underline"
          >Browse public forms</a
        >
      </header>
      <main class="flex flex-1 justify-center px-4 py-6 sm:items-center sm:py-10">
        <div class="w-full max-w-sm sm:-mt-16">
          <router-outlet />
        </div>
      </main>
      <footer class="px-4 py-6 text-center text-xs text-[var(--color-muted-foreground)]">
        &copy; {{ year }} Inform. All rights reserved.
      </footer>
    </div>
  `,
})
export class AuthLayout {
  protected readonly year = new Date().getFullYear()
}
