import { Routes } from '@angular/router';
import { authGuard, guestGuard, roleGuard } from './core/auth.guard';
import { AuditReaderRoles, RecordReaderRoles, ReviewerRoles } from './core/models';

export const routes: Routes = [
  {
    path: 'login',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/login/login.component').then((m) => m.LoginComponent),
  },
  {
    path: '',
    canActivate: [authGuard],
    children: [
      {
        path: 'dashboard',
        canActivate: [roleGuard(...ReviewerRoles)],
        loadComponent: () => import('./features/dashboard/dashboard.component').then((m) => m.DashboardComponent),
      },
      {
        path: 'cases',
        canActivate: [roleGuard(...RecordReaderRoles)],
        loadComponent: () => import('./features/cases/cases.component').then((m) => m.CasesComponent),
      },
      {
        path: 'documents',
        canActivate: [roleGuard(...RecordReaderRoles)],
        loadComponent: () => import('./features/documents/documents.component').then((m) => m.DocumentsComponent),
      },
      {
        path: 'workflows',
        canActivate: [roleGuard(...ReviewerRoles)],
        loadComponent: () => import('./features/workflows/workflows.component').then((m) => m.WorkflowsComponent),
      },
      {
        path: 'workflows/templates',
        canActivate: [roleGuard(...ReviewerRoles)],
        loadComponent: () => import('./features/workflows/workflow-templates.component').then((m) => m.WorkflowTemplatesComponent),
      },
      {
        path: 'search',
        canActivate: [roleGuard(...RecordReaderRoles)],
        loadComponent: () => import('./features/search/search.component').then((m) => m.SearchComponent),
      },
      {
        path: 'notifications',
        loadComponent: () => import('./features/notifications/notifications.component').then((m) => m.NotificationsComponent),
      },
      {
        path: 'audit',
        canActivate: [roleGuard(...AuditReaderRoles)],
        loadComponent: () => import('./features/audit/audit.component').then((m) => m.AuditComponent),
      },
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
    ],
  },
  { path: '**', redirectTo: 'dashboard' },
];
