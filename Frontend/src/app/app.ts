import { Component, inject } from '@angular/core'
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router'
import { firstValueFrom } from 'rxjs'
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

  protected async signOut() {
    await firstValueFrom(this.auth.logout())
    await this.router.navigate(['/login'])
  }
}
