import { inject } from '@angular/core'
import type { Routes } from '@angular/router'
import { AuthService } from './api/auth.service'
import { authGuard, guestGuard, signedOut } from './lib/auth-guard'
import { AppShell } from './layouts/app-shell'
import { AuthLayout } from './layouts/auth-layout'
import { oldShareLink } from './lib/old-share-link'

// The e2e suite (Frontend/e2e/) depends on these URLs. Owner pages need a session
// (authGuard). The public pages are under /o/:tenant, which names the organisation they are
// about. /forms and /batteries are public too: without a session they list the public ones of every
// organisation.

// The sign-in flow, in `AuthLayout`.
const authRoutes: Routes = [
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
]

// Everything else, in `AppShell`: after sign-in, or as a visitor.
const shellRoutes: Routes = [
  // Old links. Relative, so a redirect keeps the page and the filters.
  { path: 'browse', pathMatch: 'full', redirectTo: 'forms' },
  { path: 'browse/:id', redirectTo: 'forms' },
  { path: 'instances/forms', redirectTo: 'forms', pathMatch: 'full' },
  { path: 'instances/batteries', redirectTo: 'batteries', pathMatch: 'full' },
  { path: 'instances/forms/new', redirectTo: 'forms/new' },
  { path: 'instances/batteries/new', redirectTo: 'batteries/new' },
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
    path: 'history',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/history/history.page').then((m) => m.HistoryPage),
  },
  {
    path: 'architecture',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./pages/architecture/architecture.page').then((m) => m.ArchitecturePage),
  },
  // The API decides who may see it (Broker:Admins); anyone else reads its reason here.
  {
    path: 'broker',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/broker/broker.page').then((m) => m.BrokerPage),
  },
  {
    path: 'forms',
    loadComponent: () => import('./pages/forms/list.page').then((m) => m.FormsListPage),
  },
  {
    path: 'forms/new',
    canMatch: [signedOut],
    data: { kind: 'form' },
    loadComponent: () => import('./pages/instances/new.page').then((m) => m.NewInstancePage),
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
    loadComponent: () => import('./pages/batteries/list.page').then((m) => m.BatteriesListPage),
  },
  {
    path: 'batteries/new',
    canMatch: [signedOut],
    data: { kind: 'battery' },
    loadComponent: () => import('./pages/instances/new.page').then((m) => m.NewInstancePage),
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
  // `tenant`, `token` and `kind` are inputs of the pages.
  {
    path: 'o/:tenant',
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'forms' },
      {
        path: 'forms',
        loadComponent: () => import('./pages/forms/list.page').then((m) => m.FormsListPage),
      },
      {
        path: 'forms/new',
        data: { kind: 'form' },
        loadComponent: () => import('./pages/instances/new.page').then((m) => m.NewInstancePage),
      },
      {
        path: 'batteries',
        loadComponent: () => import('./pages/batteries/list.page').then((m) => m.BatteriesListPage),
      },
      {
        path: 'batteries/new',
        data: { kind: 'battery' },
        loadComponent: () => import('./pages/instances/new.page').then((m) => m.NewInstancePage),
      },
      {
        path: 'take/:token',
        loadComponent: () => import('./pages/take/take.page').then((m) => m.TakePage),
      },
      {
        path: 'take-battery/:token',
        loadComponent: () =>
          import('./pages/take-battery/take-battery.page').then((m) => m.TakeBatteryPage),
      },
    ],
  },
  // Share links from before they named the organisation.
  {
    path: 'take/:token',
    data: { kind: 'form' },
    canActivate: [oldShareLink],
    loadComponent: () => import('./pages/take/old-link.page').then((m) => m.OldLinkPage),
  },
  {
    path: 'take-battery/:token',
    data: { kind: 'battery' },
    canActivate: [oldShareLink],
    loadComponent: () => import('./pages/take/old-link.page').then((m) => m.OldLinkPage),
  },
  {
    path: '**',
    loadComponent: () => import('./pages/not-found.page').then((m) => m.NotFoundPage),
  },
]

// Layout routes: path '' with a component, so the URLs stay the same. The router tries the
// auth routes first and falls through to the shell, which holds Not Found.
// `/` itself redirects first: with no segments left, a layout route would match it empty.
export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    redirectTo: () => (inject(AuthService).user() ? 'form-types' : 'forms'),
  },
  { path: '', component: AuthLayout, children: authRoutes },
  { path: '', component: AppShell, children: shellRoutes },
]
