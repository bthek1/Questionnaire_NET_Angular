import { Component, computed, inject } from '@angular/core'
import { rxResource, toSignal } from '@angular/core/rxjs-interop'
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router'
import { filter, firstValueFrom, map } from 'rxjs'
import { AuthService } from '@/api/auth.service'

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app.html',
})
export class App {
  private router = inject(Router)
  protected readonly auth = inject(AuthService)
  protected readonly year = new Date().getFullYear()
  protected readonly navLinks = [
    { path: '/form-types', label: 'Form Types' },
    { path: '/forms', label: 'Forms' },
    { path: '/battery-types', label: 'Battery Types' },
    { path: '/batteries', label: 'Batteries' },
    { path: '/activity', label: 'Activity' },
  ]
  protected readonly visitorLinks = [
    { path: '/instances/forms', label: 'Forms' },
    { path: '/instances/batteries', label: 'Batteries' },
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
    return !this.auth.user() && !!url && !/^\/take(-battery)?\//.test(url)
  })
  protected readonly allowRegistration = rxResource({
    params: () => this.visitorNav() || undefined,
    stream: () => this.auth.allowsRegistration(),
  })

  protected async signOut() {
    await firstValueFrom(this.auth.logout())
    await this.router.navigate(['/instances/forms'])
  }
}
