import { bootstrapApplication } from '@angular/platform-browser'
import { appConfig } from './app/app.config'
import { AuthLayout } from './app/auth-layout'

bootstrapApplication(AuthLayout, appConfig).catch((err) => console.error(err))
