import { AuditReaderRoles, RoleName } from './models';

export interface NavItem {
  path: string;
  label: string;
  /** When set, only users holding one of these roles see the item. */
  roles?: readonly RoleName[];
}

export const NAV_ITEMS: readonly NavItem[] = [
  { path: '/dashboard', label: 'Dashboard' },
  { path: '/cases', label: 'Cases' },
  { path: '/documents', label: 'Documents' },
  { path: '/workflows', label: 'Workflows' },
  { path: '/search', label: 'Search' },
  { path: '/notifications', label: 'Notifications' },
  { path: '/audit', label: 'Audit Logs', roles: AuditReaderRoles },
];
