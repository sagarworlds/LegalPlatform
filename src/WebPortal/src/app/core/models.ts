/**
 * Request and response shapes of the platform API, as the services serialize them (camelCase JSON).
 * Role names must match ServiceDefaults.Security.Roles on the server.
 */

export const Roles = {
  SystemAdmin: 'SystemAdmin',
  OrganizationAdmin: 'OrganizationAdmin',
  ComplianceOfficer: 'ComplianceOfficer',
  SecurityAuditor: 'SecurityAuditor',
  Attorney: 'Attorney',
  Paralegal: 'Paralegal',
  Client: 'Client',
  User: 'User',
} as const;

export type RoleName = (typeof Roles)[keyof typeof Roles];

/** Roles the audit service lets read the audit trail. */
export const AuditReaderRoles: readonly RoleName[] = [
  Roles.SystemAdmin,
  Roles.ComplianceOfficer,
  Roles.SecurityAuditor,
  Roles.OrganizationAdmin,
];

// The four groups below mirror ServiceDefaults.Security.RecordAccess on the server. The services enforce the rules; the
// portal uses these only to avoid offering what would be refused.

/** Roles that create and change cases, documents and workflows. */
export const StaffRoles: readonly RoleName[] = [Roles.SystemAdmin, Roles.OrganizationAdmin, Roles.Attorney, Roles.Paralegal];

/** Roles that see all of their organization's records, its workflows and its dashboard. */
export const ReviewerRoles: readonly RoleName[] = [...StaffRoles, Roles.ComplianceOfficer];

/** Roles that may open cases, documents and search. A client gets only their own. */
export const RecordReaderRoles: readonly RoleName[] = [...ReviewerRoles, Roles.Client];

/** Roles that may upload documents. A client may add to their own only. */
export const UploaderRoles: readonly RoleName[] = [...StaffRoles, Roles.Client];

/** Roles that may define workflow templates. */
export const TemplateAdminRoles: readonly RoleName[] = [Roles.SystemAdmin, Roles.OrganizationAdmin];

export interface AuthResponse {
  accessToken: string;
  refreshToken: string;
  expiration: string;
}

export interface CurrentUser {
  id: string;
  email: string;
  displayName: string;
  /** The organization the user belongs to. Null for an account that has not been placed in one yet. */
  tenantId: string | null;
  roles: string[];
}

export interface TimelineEntry {
  id: string;
  eventDescription: string;
  createdBy: string;
  createdAt: string;
}

export interface CaseSummary {
  id: string;
  title: string;
  description: string;
  caseNumber: string;
  clientId: string;
  assignedLawyerId: string;
  status: string;
  startDate: string;
  deadline: string | null;
}

export interface CaseDetail extends CaseSummary {
  timelineEntries: TimelineEntry[];
}

export interface CreateCaseRequest {
  title: string;
  description: string;
  caseNumber: string;
  clientId: string;
  assignedLawyerId: string;
  deadline: string | null;
}

export interface DocumentVersion {
  versionId: string;
  versionNumber: number;
  fileName: string;
  fileSize: number;
  mimeType: string;
  sha256Hash: string;
  createdBy: string;
  createdDate: string;
  changeComment: string;
  isCurrent: boolean;
}

export interface DocumentSummary {
  id: string;
  title: string;
  category: string;
  ownerId: string;
  createdDate: string;
  status: string;
  currentVersion: DocumentVersion | null;
}

export interface UploadResult {
  documentId: string;
  versionId: string;
  message: string;
}

export interface WorkflowStep {
  stepId: string;
  stepOrder: number;
  stepName: string;
  assignedRole: string;
  dueInDays: number;
  isRequired: boolean;
}

export interface WorkflowTemplate {
  id: string;
  name: string;
  description: string;
  isActive: boolean;
  version: number;
  steps: WorkflowStep[];
}

export interface StepDefinition {
  stepName: string;
  assignedRole: string;
  dueInDays: number;
  isRequired: boolean;
}

export interface CreateTemplateRequest {
  name: string;
  description: string;
  steps: StepDefinition[];
}

export interface StartWorkflowRequest {
  templateId: string;
  entityType: string;
  entityId: string;
}

export interface WorkflowHistoryEntry {
  historyId: string;
  stepId: string;
  action: string;
  userId: string;
  comments: string;
  actionDate: string;
}

export interface WorkflowInstanceSummary {
  id: string;
  workflowTemplateId: string;
  templateName: string;
  entityType: string;
  entityId: string;
  status: string;
  currentStepOrder: number;
  currentStepName: string | null;
  currentStepRole: string | null;
  startedAt: string | null;
  /** True when the workflow is pending and the signed-in user holds the current step's role. */
  canAction: boolean;
}

export interface WorkflowInstanceDetail {
  id: string;
  workflowTemplateId: string;
  templateName: string;
  entityType: string;
  entityId: string;
  currentStepOrder: number;
  status: string;
  steps: WorkflowStep[];
  history: WorkflowHistoryEntry[];
}

export interface SearchItem {
  id: string;
  tenantId: string;
  title: string;
  description: string;
  type: string;
  lastModified: string;
}

export interface AuditLog {
  id: string;
  timestamp: string;
  tenantId: string;
  userId: string;
  serviceName: string;
  entityType: string;
  entityId: string;
  action: string;
  outcome: string;
  oldValues: string;
  newValues: string;
  ipAddress: string;
  userAgent: string;
  correlationId: string;
  traceId: string;
  hash: string;
}

export interface AuditFilters {
  action?: string;
  entityType?: string;
  entityId?: string;
}

export interface NotificationItem {
  id: string;
  channel: string;
  subject: string;
  message: string;
  status: string;
  priority: string;
  createdDate: string;
  sentDate: string | null;
  isRead: boolean;
}

export interface DashboardStats {
  workflowsAssigned: number;
  workflowsCompleted: number;
  completionRate: number;
  lastUpdated: string;
}

/** RFC 7807 problem details, as returned by the services for validation and authorization failures. */
export interface ProblemDetails {
  title?: string;
  status?: number;
  detail?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}
