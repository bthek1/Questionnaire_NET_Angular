import { provideHttpClient, withInterceptors } from '@angular/common/http'
import {
  type ApplicationConfig,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core'
import { provideRouter, withComponentInputBinding } from '@angular/router'
import { firstValueFrom } from 'rxjs'
import { AuthService } from '@shared/api/auth.service'
import { problemInterceptor } from '@shared/api/http'
import { routes } from './app.routes'

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([problemInterceptor])),
    // guestGuard needs to know about the session before the first navigation.
    provideAppInitializer(() => firstValueFrom(inject(AuthService).load())),
  ],
}
