import type { Routes } from '@angular/router'

// Same URLs as the React app (Frontend/src/routes/). The e2e parity suite depends on them.
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'questionnaire-types' },
  {
    path: 'questionnaire-types',
    loadComponent: () => import('./pages/questionnaire-types/list.page').then((m) => m.QuestionnaireTypesListPage),
  },
  {
    path: 'questionnaire-types/new',
    loadComponent: () => import('./pages/questionnaire-types/new.page').then((m) => m.NewQuestionnaireTypePage),
  },
  {
    path: 'questionnaire-types/share',
    loadComponent: () => import('./pages/questionnaire-types/share.page').then((m) => m.ShareLinksPage),
  },
  {
    path: 'questionnaire-types/:id/json',
    loadComponent: () => import('./pages/questionnaire-types/builder.page').then((m) => m.BuilderPage),
  },
  {
    path: 'questionnaires',
    loadComponent: () => import('./pages/questionnaires/list.page').then((m) => m.QuestionnairesListPage),
  },
  {
    path: 'questionnaires/new',
    loadComponent: () => import('./pages/questionnaires/new.page').then((m) => m.NewQuestionnairePage),
  },
  { path: 'questionnaires/:id', pathMatch: 'full', redirectTo: '/questionnaires/:id/results' },
  {
    path: 'questionnaires/:id/results',
    loadComponent: () => import('./pages/questionnaires/results.page').then((m) => m.ResultsPage),
  },
  {
    path: 'questionnaires/:id/view',
    loadComponent: () => import('./pages/questionnaires/view.page').then((m) => m.QuestionnaireViewPage),
  },
  { path: 'questionnaires/:id/:responseId', redirectTo: '/questionnaires/:id/results' },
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
