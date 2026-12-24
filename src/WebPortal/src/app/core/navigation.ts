import { AuthService } from './auth.service';
import { AuditReaderRoles, RecordReaderRoles, ReviewerRoles, RoleName } from './models';

export interface NavItem {
  path: string;
  label: string;
  /** When set, only users holding one of these roles see the item. */
  roles?: readonly RoleName[];
}

export const NAV_ITEMS: readonly NavItem[] = [
  { path: '/dashboard', label: 'Dashboard', roles: ReviewerRoles },
  { path: '/cases', label: 'Cases', roles: RecordReaderRoles },
  { path: '/documents', label: 'Documents', roles: RecordReaderRoles },
  { path: '/workflows', label: 'Workflows', roles: ReviewerRoles },
  { path: '/search', label: 'Search', roles: RecordReaderRoles },
  { path: '/notifications', label: 'Notifications' },
  { path: '/audit', label: 'Audit Logs', roles: AuditReaderRoles },
];

/**
 * Where someone lands when they did not ask for a page, or asked for one their role cannot open. It must be a page
 * their role can open, or the guard that sent them there would send them away again, without end.
 */
export function homePath(auth: Pick<AuthService, 'hasAnyRole'>): string {
  if (auth.hasAnyRole(ReviewerRoles)) {
    return '/dashboard';
  }
  if (auth.hasAnyRole(RecordReaderRoles)) {
    return '/cases';
  }
  return auth.hasAnyRole(AuditReaderRoles) ? '/audit' : '/notifications';
}
