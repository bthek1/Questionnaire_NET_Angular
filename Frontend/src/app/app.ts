import { Component } from '@angular/core'
import { RouterOutlet } from '@angular/router'

/** The layouts are routes: `AuthLayout` for the sign-in flow, `AppShell` for the rest. */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
})
export class App {}
