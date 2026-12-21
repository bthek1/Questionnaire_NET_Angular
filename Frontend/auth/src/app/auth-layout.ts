import { Component } from '@angular/core'
import { RouterOutlet } from '@angular/router'

/**
 * The root of the auth app: sign in, create an account and reset a password. Links to the
 * Forms app are plain `href`s, because it is another app on the same origin.
 */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: `
    <div class="flex min-h-dvh flex-col">
      <header class="flex h-16 items-center justify-between gap-4 px-4 sm:px-6">
        <a href="/" class="shrink-0" data-testid="auth-logo"
          ><img src="logo.svg" alt="Inform" class="h-9 w-auto"
        /></a>
        <a
          href="/forms"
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
