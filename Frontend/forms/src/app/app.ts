import { Component } from '@angular/core'
import { RouterOutlet } from '@angular/router'

/** `AppShell` is a layout route around every page. The sign-in pages are the auth app (Frontend/auth/). */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
})
export class App {}
