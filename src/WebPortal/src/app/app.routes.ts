import { Routes } from '@angular/router';
import { authGuard, guestGuard, roleGuard } from './core/auth.guard';
import { AuditReaderRoles } from './core/models';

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
      { path: 'dashboard', loadComponent: () => import('./features/dashboard/dashboard.component').then((m) => m.DashboardComponent) },
      { path: 'cases', loadComponent: () => import('./features/cases/cases.component').then((m) => m.CasesComponent) },
      { path: 'documents', loadComponent: () => import('./features/documents/documents.component').then((m) => m.DocumentsComponent) },
      { path: 'workflows', loadComponent: () => import('./features/workflows/workflows.component').then((m) => m.WorkflowsComponent) },
      {
        path: 'workflows/templates',
        loadComponent: () => import('./features/workflows/workflow-templates.component').then((m) => m.WorkflowTemplatesComponent),
      },
      { path: 'search', loadComponent: () => import('./features/search/search.component').then((m) => m.SearchComponent) },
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
