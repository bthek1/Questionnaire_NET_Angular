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
import { apiInterceptor } from '@/api/http'
import { routes } from './app.routes'

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([apiInterceptor])),
    // The guards need to know about the session before the first navigation.
    provideAppInitializer(() => firstValueFrom(inject(AuthService).load())),
  ],
}
