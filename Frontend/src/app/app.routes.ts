import { inject } from '@angular/core'
import type { Routes } from '@angular/router'
import { AuthService } from './api/auth.service'
import { authGuard, guestGuard, visitorGuard } from './lib/auth-guard'

// The e2e suite (Frontend/e2e/) depends on these URLs. Owner pages need a session
// (authGuard); browse, instances, the take pages and Not Found are public.
export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    redirectTo: () => (inject(AuthService).user() ? 'form-types' : 'instances/forms'),
  },
  // The list of open forms used to be here; old links still work.
  { path: 'browse', pathMatch: 'full', redirectTo: '/instances/forms' },
  {
    path: 'browse/:id',
    loadComponent: () => import('./pages/browse/preview.page').then((m) => m.BrowsePreviewPage),
  },
  {
    path: 'instances/forms',
    canActivate: [visitorGuard('/forms')],
    loadComponent: () => import('./pages/instances/forms.page').then((m) => m.FormInstancesPage),
  },
  {
    path: 'instances/batteries',
    canActivate: [visitorGuard('/batteries')],
    loadComponent: () =>
      import('./pages/instances/batteries.page').then((m) => m.BatteryInstancesPage),
  },
  // `kind` is a route input of NewInstancePage.
  {
    path: 'instances/forms/new',
    canActivate: [visitorGuard('/forms/new')],
    data: { kind: 'form' },
    loadComponent: () => import('./pages/instances/new.page').then((m) => m.NewInstancePage),
  },
  {
    path: 'instances/batteries/new',
    canActivate: [visitorGuard('/batteries/new')],
    data: { kind: 'battery' },
    loadComponent: () => import('./pages/instances/new.page').then((m) => m.NewInstancePage),
  },
  {
    path: 'login',
    canActivate: [guestGuard],
    loadComponent: () => import('./pages/auth/login.page').then((m) => m.LoginPage),
  },
  {
    path: 'register',
    canActivate: [guestGuard],
    loadComponent: () => import('./pages/auth/register.page').then((m) => m.RegisterPage),
  },
  // Public: a reset must work whether or not the browser is signed in.
  {
    path: 'forgot-password',
    loadComponent: () =>
      import('./pages/auth/forgot-password.page').then((m) => m.ForgotPasswordPage),
  },
  {
    path: 'reset-password',
    loadComponent: () =>
      import('./pages/auth/reset-password.page').then((m) => m.ResetPasswordPage),
  },
  {
    path: 'account',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/auth/account.page').then((m) => m.AccountPage),
  },
  {
    path: 'form-types',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/form-types/list.page').then((m) => m.FormTypesListPage),
  },
  {
    path: 'form-types/new',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/form-types/new.page').then((m) => m.NewFormTypePage),
  },
  {
    path: 'form-types/share',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/form-types/share.page').then((m) => m.ShareLinksPage),
  },
  {
    path: 'form-types/:id/json',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/form-types/builder.page').then((m) => m.BuilderPage),
  },
  {
    path: 'activity',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/activity/activity.page').then((m) => m.ActivityPage),
  },
  {
    path: 'forms',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/forms/list.page').then((m) => m.FormsListPage),
  },
  {
    path: 'forms/new',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/forms/new.page').then((m) => m.NewFormPage),
  },
  { path: 'forms/:id', pathMatch: 'full', redirectTo: '/forms/:id/results' },
  {
    path: 'forms/:id/results',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/forms/results.page').then((m) => m.ResultsPage),
  },
  {
    path: 'forms/:id/replay',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/forms/replay.page').then((m) => m.ReplayPage),
  },
  {
    path: 'forms/:id/view',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/forms/view.page').then((m) => m.FormViewPage),
  },
  { path: 'forms/:id/:responseId', redirectTo: '/forms/:id/results' },
  {
    path: 'take/:id',
    loadComponent: () => import('./pages/take/take.page').then((m) => m.TakePage),
  },
  {
    path: 'battery-types',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./pages/battery-types/list.page').then((m) => m.BatteryTypesListPage),
  },
  {
    path: 'battery-types/new',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/battery-types/new.page').then((m) => m.NewBatteryTypePage),
  },
  {
    path: 'battery-types/:id',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./pages/battery-types/edit.page').then((m) => m.BatteryTypeEditPage),
  },
  {
    path: 'batteries',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/batteries/list.page').then((m) => m.BatteriesListPage),
  },
  {
    path: 'batteries/new',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/batteries/new.page').then((m) => m.NewBatteryPage),
  },
  {
    path: 'batteries/:id',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/batteries/detail.page').then((m) => m.BatteryDetailPage),
  },
  {
    path: 'take-battery/:shareToken',
    loadComponent: () =>
      import('./pages/take-battery/take-battery.page').then((m) => m.TakeBatteryPage),
  },
  {
    path: '**',
    loadComponent: () => import('./pages/not-found.page').then((m) => m.NotFoundPage),
  },
]
