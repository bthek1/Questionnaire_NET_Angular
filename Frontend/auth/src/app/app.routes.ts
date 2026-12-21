import { inject } from '@angular/core'
import type { CanActivateFn, Routes } from '@angular/router'
import { AuthService } from '@shared/api/auth.service'
import { FullPageNavigation } from '@shared/lib/sign-in'
import { ForgotPasswordPage } from './pages/forgot-password.page'
import { LoginPage } from './pages/login.page'
import { RegisterPage } from './pages/register.page'
import { ResetPasswordPage } from './pages/reset-password.page'

/** Login and register: a signed-in user has nothing to do there, so on to the Forms app. */
export const guestGuard: CanActivateFn = () => {
  if (!inject(AuthService).user()) return true
  inject(FullPageNavigation).assign('/form-types')
  return false
}

// Served under /auth (baseHref), so 'login' is /auth/login. The Forms app sends its old
// /login, /register, /forgot-password and /reset-password links here with their query. The
// pages are small, so they load with the app instead of lazily.
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'login' },
  { path: 'login', canActivate: [guestGuard], component: LoginPage },
  { path: 'register', canActivate: [guestGuard], component: RegisterPage },
  // Public: a reset must work whether or not the browser is signed in.
  { path: 'forgot-password', component: ForgotPasswordPage },
  { path: 'reset-password', component: ResetPasswordPage },
  { path: '**', redirectTo: 'login' },
]
