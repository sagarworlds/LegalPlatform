import { signal } from '@angular/core';
import {
  AuditLog,
  CaseDetail,
  CaseSummary,
  CurrentUser,
  DocumentSummary,
  DocumentVersion,
  NotificationItem,
  SearchItem,
  WorkflowInstanceDetail,
  WorkflowInstanceSummary,
  WorkflowTemplate,
} from '../core/models';

export const GUID_A = '3fa85f64-5717-4562-b3fc-2c963f66afa6';
export const GUID_B = '9b2c1d34-1111-4222-8333-444455556666';

export const aUser = (overrides: Partial<CurrentUser> = {}): CurrentUser => ({
  id: GUID_A,
  email: 'jane@firm.com',
  displayName: 'Jane Doe',
  tenantId: GUID_B,
  roles: ['Attorney'],
  ...overrides,
});

/** The part of AuthService a component reads, for the given user. */
export const authFor = (user: CurrentUser = aUser()) => ({
  user: signal(user),
  hasAnyRole: (roles: readonly string[]) => roles.some((role) => user.roles.includes(role)),
});

export const aCase = (overrides: Partial<CaseSummary> = {}): CaseSummary => ({
  id: 'case-1',
  title: 'Acme v. Roadrunner',
  description: 'Contract dispute',
  caseNumber: 'CASE-1',
  clientId: GUID_B,
  assignedLawyerId: GUID_A,
  status: 'Open',
  startDate: '2026-01-02T00:00:00Z',
  deadline: null,
  ...overrides,
});

export const aCaseDetail = (overrides: Partial<CaseDetail> = {}): CaseDetail => ({
  ...aCase(),
  timelineEntries: [{ id: 't1', eventDescription: 'Case opened', createdBy: GUID_A, createdAt: '2026-01-02T10:00:00Z' }],
  ...overrides,
});

export const aVersion = (overrides: Partial<DocumentVersion> = {}): DocumentVersion => ({
  versionId: 'v1',
  versionNumber: 1,
  fileName: 'nda.pdf',
  fileSize: 2048,
  mimeType: 'application/pdf',
  sha256Hash: 'abc',
  createdBy: GUID_A,
  createdDate: '2026-01-03T00:00:00Z',
  changeComment: 'Initial',
  isCurrent: true,
  ...overrides,
});

export const aDocument = (overrides: Partial<DocumentSummary> = {}): DocumentSummary => ({
  id: 'doc-1',
  title: 'NDA',
  category: 'Contract',
  ownerId: GUID_A,
  createdDate: '2026-01-03T00:00:00Z',
  status: 'Active',
  currentVersion: aVersion(),
  ...overrides,
});

export const aTemplate = (overrides: Partial<WorkflowTemplate> = {}): WorkflowTemplate => ({
  id: 'tpl-1',
  name: 'Contract review',
  description: 'Two-step review',
  isActive: true,
  version: 1,
  steps: [
    { stepId: 's1', stepOrder: 1, stepName: 'Attorney review', assignedRole: 'Attorney', dueInDays: 3, isRequired: true },
    { stepId: 's2', stepOrder: 2, stepName: 'Final sign-off', assignedRole: 'SystemAdmin', dueInDays: 2, isRequired: true },
  ],
  ...overrides,
});

export const aWorkflowSummary = (overrides: Partial<WorkflowInstanceSummary> = {}): WorkflowInstanceSummary => ({
  id: 'wf-1',
  workflowTemplateId: 'tpl-1',
  templateName: 'Contract review',
  entityType: 'Case',
  entityId: 'case-1',
  status: 'Pending',
  currentStepOrder: 1,
  currentStepName: 'Attorney review',
  currentStepRole: 'Attorney',
  startedAt: '2026-01-04T00:00:00Z',
  canAction: true,
  ...overrides,
});

export const aWorkflowDetail = (overrides: Partial<WorkflowInstanceDetail> = {}): WorkflowInstanceDetail => ({
  id: 'wf-1',
  workflowTemplateId: 'tpl-1',
  templateName: 'Contract review',
  entityType: 'Case',
  entityId: 'case-1',
  currentStepOrder: 1,
  status: 'Pending',
  steps: aTemplate().steps,
  history: [],
  ...overrides,
});

export const aSearchItem = (overrides: Partial<SearchItem> = {}): SearchItem => ({
  id: 'case-1',
  tenantId: GUID_B,
  title: 'Acme v. Roadrunner',
  description: 'Contract dispute',
  type: 'Case',
  lastModified: '2026-01-05T00:00:00Z',
  ...overrides,
});

export const anAuditLog = (overrides: Partial<AuditLog> = {}): AuditLog => ({
  id: 'a1',
  timestamp: '2026-01-06T12:00:00Z',
  tenantId: GUID_B,
  userId: GUID_A,
  serviceName: 'CaseService',
  entityType: 'Case',
  entityId: 'case-1',
  action: 'Create',
  outcome: 'Success',
  oldValues: '',
  newValues: '',
  ipAddress: '10.0.0.1',
  userAgent: 'jasmine',
  correlationId: 'c',
  traceId: 't',
  hash: 'h',
  ...overrides,
});

export const aNotification = (overrides: Partial<NotificationItem> = {}): NotificationItem => ({
  id: 'n1',
  channel: 'InApp',
  subject: 'Workflow approved',
  message: 'Your workflow was approved.',
  status: 'Sent',
  priority: 'Normal',
  createdDate: '2026-01-07T00:00:00Z',
  sentDate: null,
  isRead: false,
  ...overrides,
});
