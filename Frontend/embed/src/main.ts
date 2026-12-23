import { bootstrapApplication } from '@angular/platform-browser'
import { provideBrowserGlobalErrorListeners } from '@angular/core'
import { EmbedApp } from './app/embed-app'

bootstrapApplication(EmbedApp, { providers: [provideBrowserGlobalErrorListeners()] }).catch((err) =>
  console.error(err),
)
