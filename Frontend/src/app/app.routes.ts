import type { Routes } from '@angular/router'

// The e2e suite (Frontend/e2e/) depends on these URLs.
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'form-types' },
  {
    path: 'form-types',
    loadComponent: () => import('./pages/form-types/list.page').then((m) => m.FormTypesListPage),
  },
  {
    path: 'form-types/new',
    loadComponent: () => import('./pages/form-types/new.page').then((m) => m.NewFormTypePage),
  },
  {
    path: 'form-types/share',
    loadComponent: () => import('./pages/form-types/share.page').then((m) => m.ShareLinksPage),
  },
  {
    path: 'form-types/:id/json',
    loadComponent: () => import('./pages/form-types/builder.page').then((m) => m.BuilderPage),
  },
  {
    path: 'forms',
    loadComponent: () => import('./pages/forms/list.page').then((m) => m.FormsListPage),
  },
  {
    path: 'forms/new',
    loadComponent: () => import('./pages/forms/new.page').then((m) => m.NewFormPage),
  },
  { path: 'forms/:id', pathMatch: 'full', redirectTo: '/forms/:id/results' },
  {
    path: 'forms/:id/results',
    loadComponent: () => import('./pages/forms/results.page').then((m) => m.ResultsPage),
  },
  {
    path: 'forms/:id/replay',
    loadComponent: () => import('./pages/forms/replay.page').then((m) => m.ReplayPage),
  },
  {
    path: 'forms/:id/view',
    loadComponent: () => import('./pages/forms/view.page').then((m) => m.FormViewPage),
  },
  { path: 'forms/:id/:responseId', redirectTo: '/forms/:id/results' },
  {
    path: 'take/:id',
    loadComponent: () => import('./pages/take/take.page').then((m) => m.TakePage),
  },
  {
    path: 'battery-types',
    loadComponent: () => import('./pages/battery-types/list.page').then((m) => m.BatteryTypesListPage),
  },
  {
    path: 'battery-types/new',
    loadComponent: () => import('./pages/battery-types/new.page').then((m) => m.NewBatteryTypePage),
  },
  {
    path: 'battery-types/:id',
    loadComponent: () => import('./pages/battery-types/edit.page').then((m) => m.BatteryTypeEditPage),
  },
  {
    path: 'batteries',
    loadComponent: () => import('./pages/batteries/list.page').then((m) => m.BatteriesListPage),
  },
  {
    path: 'batteries/new',
    loadComponent: () => import('./pages/batteries/new.page').then((m) => m.NewBatteryPage),
  },
  {
    path: 'batteries/:id',
    loadComponent: () => import('./pages/batteries/detail.page').then((m) => m.BatteryDetailPage),
  },
  {
    path: 'take-battery/:shareToken',
    loadComponent: () => import('./pages/take-battery/take-battery.page').then((m) => m.TakeBatteryPage),
  },
  {
    path: '**',
    loadComponent: () => import('./pages/not-found.page').then((m) => m.NotFoundPage),
  },
]
