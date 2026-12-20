import { Component, computed, ElementRef, inject, signal, viewChild } from '@angular/core'
import { rxResource, toSignal } from '@angular/core/rxjs-interop'
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router'
import { filter, firstValueFrom, map } from 'rxjs'
import { AuthService } from '@/api/auth.service'
import { OrganisationSetup } from '@/api/http'

/** Header, sidebar and footer around every page but the sign-in flow (`AuthLayout`). */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app-shell.html',
  host: { '(document:keydown.escape)': 'closeMenu()' },
})
export class AppShell {
  private router = inject(Router)
  protected readonly auth = inject(AuthService)
  protected readonly setup = inject(OrganisationSetup)
  protected readonly year = new Date().getFullYear()
  private readonly ownerLinks = [
    { path: '/form-types', label: 'Form Types' },
    { path: '/forms', label: 'Forms' },
    { path: '/battery-types', label: 'Battery Types' },
    { path: '/batteries', label: 'Batteries' },
    { path: '/activity', label: 'Activity' },
    { path: '/history', label: 'History' },
    { path: '/architecture', label: 'Architecture' },
  ]

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      map((e) => e.urlAfterRedirects),
    ),
  )
  // A respondent came for one form: a take page shows them only the logo. Hidden until
  // the first navigation ends too, so the links do not flash there.
  protected readonly visitorNav = computed(() => {
    const url = this.url()
    return !this.auth.user() && !!url && !/^(\/o\/[^/]+)?\/take(-battery)?\//.test(url)
  })
  protected readonly allowRegistration = rxResource({
    params: () => this.visitorNav() || undefined,
    stream: () => this.auth.allowsRegistration(),
  })
  /** The sidebar. Empty hides it. */
  protected readonly links = computed(() => {
    const user = this.auth.user()
    if (user) {
      return user.canSeeBroker
        ? [...this.ownerLinks, { path: '/broker', label: 'RabbitMQ' }]
        : this.ownerLinks
    }
    if (!this.visitorNav()) return []
    const canRegister = this.allowRegistration.hasValue() && this.allowRegistration.value()
    // On the public page of one organisation, its own lists.
    const base = /^\/o\/[^/]+/.exec(this.url()!)?.[0] ?? ''
    return [
      { path: `${base}/forms`, label: 'Forms' },
      { path: `${base}/batteries`, label: 'Batteries' },
      ...(canRegister ? [{ path: '/register', label: 'Create account' }] : []),
      { path: '/login', label: 'Sign in' },
    ]
  })

  /** The sidebar as a drawer, on screens too narrow to show it all the time. */
  protected readonly menuOpen = signal(false)
  private readonly menuButton = viewChild<ElementRef<HTMLElement>>('menuButton')

  protected closeMenu() {
    if (!this.menuOpen()) return
    this.menuOpen.set(false)
    this.menuButton()?.nativeElement.focus()
  }

  protected async signOut() {
    await firstValueFrom(this.auth.logout())
    await this.router.navigate(['/login'])
  }
}
