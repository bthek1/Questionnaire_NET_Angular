import { Component } from '@angular/core'
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router'

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app.html',
})
export class App {
  protected readonly year = new Date().getFullYear()
  protected readonly navLinks = [
    { path: '/questionnaire-types', label: 'Questionnaire Types' },
    { path: '/questionnaires', label: 'Questionnaires' },
    { path: '/battery-types', label: 'Battery Types' },
    { path: '/batteries', label: 'Batteries' },
  ]
}
