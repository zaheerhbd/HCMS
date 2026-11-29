import { Routes } from '@angular/router';

export const ADMIN_ROUTES: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'users' },
  {
    path: 'users',
    title: 'Users and roles · HCMS',
    loadComponent: () =>
      import('./users/user-management.component').then(m => m.UserManagementComponent)
  },
  {
    path: 'audit',
    title: 'Audit log · HCMS',
    loadComponent: () =>
      import('./audit-log/audit-log.component').then(m => m.AuditLogComponent)
  }
];
