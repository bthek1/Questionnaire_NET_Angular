import { HttpBackend, provideHttpClient } from '@angular/common/http'
import { bootstrapApplication } from '@angular/platform-browser'
import { inject, provideBrowserGlobalErrorListeners } from '@angular/core'
import { SURVEY_TRANSPORT } from '@/lib/survey-transport'
import { EmbedApp } from './app/embed-app'
import { BridgeBackend, bridgeTransport } from './app/bridge'
import { NativeChannel } from './app/native'

// Inside the app every request goes through .NET; in a plain browser (dev) straight to /api.
const bridged = !!window.HybridWebView

bootstrapApplication(EmbedApp, {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(),
    bridged
      ? [
          { provide: HttpBackend, useExisting: BridgeBackend },
          { provide: SURVEY_TRANSPORT, useFactory: () => bridgeTransport(inject(NativeChannel)) },
        ]
      : [],
  ],
}).catch((err) => console.error(err))
