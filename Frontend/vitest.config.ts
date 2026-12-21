// Only for the VS Code Vitest extension, which runs plain `vitest` and needs a
// config file. `ng test` (runnerConfig: false) ignores this file, so `just test`
// stays the source of truth. Keep the test options in line with ng test.
import angular from '@analogjs/vite-plugin-angular'
import { createRequire } from 'node:module'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { defineConfig } from 'vitest/config'

// Plain Node resolution picks the package's UMD `main`, but the pnpm patch for
// Angular 22 only fixes the fesm2015 build that ng test uses.
const surveyAngularUi = join(
  dirname(createRequire(import.meta.url).resolve('survey-angular-ui/package.json')),
  'fesm2015/survey-angular-ui.js',
)

export default defineConfig({
  plugins: [angular({ tsconfig: 'forms/tsconfig.spec.json' })],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./forms/src/app', import.meta.url)),
      '@shared': fileURLToPath(new URL('./shared', import.meta.url)),
      'survey-angular-ui': surveyAngularUi,
    },
  },
  test: {
    globals: true,
    environment: 'jsdom',
    include: ['forms/src/**/*.spec.ts', 'shared/**/*.spec.ts', 'auth/src/**/*.spec.ts'],
    setupFiles: ['vitest.setup.ts'],
    server: { deps: { inline: ['survey-angular-ui'] } },
  },
})
