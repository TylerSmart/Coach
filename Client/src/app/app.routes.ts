import { Routes } from '@angular/router';
import { APP_NAME } from './app.branding';
import { authGuard, guestGuard } from './core/guards/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./features/auth/login.component').then((m) => m.LoginComponent),
    canActivate: [guestGuard],
  },
  {
    path: 'about',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'about' },
    title: `${APP_NAME} | About`,
  },
  {
    path: 'privacy',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'privacy' },
    title: `${APP_NAME} | Privacy Policy`,
  },
  {
    path: 'terms',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'terms' },
    title: `${APP_NAME} | Terms of Service`,
  },
  {
    path: 'oauth/authorize',
    loadComponent: () =>
      import('./features/oauth-consent/oauth-consent/oauth-consent.component').then(
        (m) => m.OAuthConsentComponent,
      ),
    canActivate: [authGuard],
  },
  {
    path: '',
    loadComponent: () =>
      import('./features/shell/app-shell/app-shell.component').then((m) => m.AppShellComponent),
    canActivate: [authGuard],
    children: [
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'today',
      },
      {
        path: 'dashboard',
        pathMatch: 'full',
        redirectTo: 'today',
      },
      {
        path: 'today',
        loadComponent: () =>
          import('./features/today/today-hub/today-hub.component').then((m) => m.TodayHubComponent),
      },
      {
        path: 'schedule',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/schedule/schedule-planner/schedule-planner.component').then(
            (m) => m.SchedulePlannerComponent,
          ),
      },
      {
        path: 'goals',
        loadComponent: () =>
          import('./features/goals/goals-workspace/goals-workspace.component').then(
            (m) => m.GoalsWorkspaceComponent,
          ),
      },
      {
        path: 'coach',
        loadComponent: () =>
          import('./features/coach/coach-hub/coach-hub.component').then((m) => m.CoachHubComponent),
      },
      {
        path: 'analytics',
        loadComponent: () =>
          import('./features/analytics/analytics-dashboard/analytics-dashboard.component').then(
            (m) => m.AnalyticsDashboardComponent,
          ),
      },
      {
        path: 'settings',
        loadComponent: () =>
          import('./features/settings/coach-settings/coach-settings.component').then(
            (m) => m.CoachSettingsComponent,
          ),
      },
    ],
  },
  {
    path: '**',
    redirectTo: 'today',
  },
];
