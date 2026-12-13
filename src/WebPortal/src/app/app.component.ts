import {
  Component,
  ElementRef,
  OnDestroy,
  OnInit,
  ViewChild,
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Subject, takeUntil } from 'rxjs';
import { ApiService } from './services/api.service';
import {
  AuthSessionService,
  PORTAL_STORAGE_KEYS,
  clearPortalStorage,
} from './interceptors/auth.interceptor';
import { environment } from '../environments/environment';

const GUID_REGEX =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const EMPTY_GUID = '00000000-0000-0000-0000-000000000000';
const ROLE_CLAIM_URI =
  'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';
const NAME_ID_CLAIM_URI =
  'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier';
const EMAIL_CLAIM_URI =
  'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './app.component.html',
  styleUrl: './app.component.css',
})
export class AppComponent implements OnInit, OnDestroy {
  @ViewChild('fileInput') fileInput?: ElementRef<HTMLInputElement>;

  title = 'Legal Platform Admin Portal';
  activeTab: string = 'dashboard';
  isAuthenticated: boolean = false;
  loading: boolean = false;
  errorMsg: string = '';
  authSuccessMsg: string = '';
  mobileMenuOpen: boolean = false;

  // Auth fields
  isRegisterMode: boolean = false;
  emailInput: string = '';
  passwordInput: string = '';
  firstNameInput: string = '';
  lastNameInput: string = '';
  userEmail: string = '';
  userRole: string = '';
  userTenantId: string = '';
  private currentUserId: string = '';

  // Dashboard / Reports metrics
  workflowsAssigned: number = 0;
  workflowsCompleted: number = 0;
  completionRate: number = 0;
  lastUpdated: string = '';

  // Cases state
  cases: any[] = [];
  selectedCase: any = null;
  newCaseTitle: string = '';
  newCaseDescription: string = '';
  newCaseNumber: string = '';
  newCaseClientId: string = '';
  newCaseLawyerId: string = '';
  newCaseDeadline: string = '';
  newTimelineNote: string = '';

  // Documents state
  documents: any[] = [];
  selectedDocument: any = null;
  newDocumentTitle: string = '';
  newDocumentCategory: string = 'Contract';
  selectedFile: File | null = null;

  // Search state
  searchQuery: string = '';
  searchTypeFilter: string = '';
  searchResults: any[] = [];
  hasSearched: boolean = false;

  // Audit Logs state
  auditLogs: any[] = [];
  auditActionFilter: string = '';
  auditTypeFilter: string = '';
  exportedLogs: string = '';

  private readonly tabLoadCancel$ = new Subject<void>();
  private readonly destroy$ = new Subject<void>();

  constructor(
    private apiService: ApiService,
    private authSession: AuthSessionService
  ) {}

  ngOnInit(): void {
    this.authSession.logout$
      .pipe(takeUntil(this.destroy$))
      .subscribe(() => this.logout());

    this.authSession.tokenRefreshed$
      .pipe(takeUntil(this.destroy$))
      .subscribe((newToken) => {
        const decoded = this.parseJwt(newToken);
        if (decoded) {
          this.applyDecodedClaims(decoded, this.userEmail);
        }
      });

    const savedToken = sessionStorage.getItem(PORTAL_STORAGE_KEYS.accessToken);
    if (!savedToken) {
      return;
    }

    const decoded = this.parseJwt(savedToken);
    if (!decoded) {
      clearPortalStorage();
      return;
    }

    const savedEmail =
      sessionStorage.getItem(PORTAL_STORAGE_KEYS.userEmail) || '';
    const savedRefresh = sessionStorage.getItem(
      PORTAL_STORAGE_KEYS.refreshToken
    );

    if (this.isTokenExpired(decoded)) {
      if (!savedRefresh) {
        clearPortalStorage();
        return;
      }

      this.loading = true;
      this.apiService.refreshToken(savedToken, savedRefresh).subscribe({
        next: (res: any) => {
          if (res?.accessToken) {
            this.processAuthSuccess(
              res.accessToken,
              res.refreshToken || savedRefresh,
              savedEmail
            );
          } else {
            clearPortalStorage();
            this.loading = false;
          }
        },
        error: () => {
          clearPortalStorage();
          this.loading = false;
        },
      });
      return;
    }

    this.applyDecodedClaims(decoded, savedEmail);
    this.isAuthenticated = true;
    this.loadActiveTabData();
  }

  ngOnDestroy(): void {
    this.tabLoadCancel$.next();
    this.tabLoadCancel$.complete();
    this.destroy$.next();
    this.destroy$.complete();
  }

  toggleAuthMode(registerMode: boolean): void {
    this.isRegisterMode = registerMode;
    this.errorMsg = '';
    this.authSuccessMsg = '';
  }

  toggleMobileMenu(): void {
    this.mobileMenuOpen = !this.mobileMenuOpen;
  }

  login(): void {
    const email = this.emailInput.trim();
    if (!email || !this.passwordInput) {
      this.errorMsg = 'Please enter both email and password.';
      return;
    }

    this.loading = true;
    this.errorMsg = '';
    this.authSuccessMsg = '';

    this.apiService.login({ email, password: this.passwordInput }).subscribe({
      next: (res: any) => {
        if (!res?.accessToken) {
          this.loading = false;
          this.errorMsg = 'Authentication response did not include an access token.';
          return;
        }
        this.processAuthSuccess(
          res.accessToken,
          res.refreshToken || '',
          email
        );
      },
      error: (err) => this.handleError(err),
    });
  }

  register(): void {
    const email = this.emailInput.trim();
    const firstName = this.firstNameInput.trim();
    const lastName = this.lastNameInput.trim();

    if (!email || !this.passwordInput || !firstName || !lastName) {
      this.errorMsg =
        'Please enter first name, last name, email, and password.';
      return;
    }

    this.loading = true;
    this.errorMsg = '';
    this.authSuccessMsg = '';

    this.apiService
      .register({
        email,
        password: this.passwordInput,
        firstName,
        lastName,
      })
      .subscribe({
        next: (res: any) => {
          this.loading = false;
          this.isRegisterMode = false;
          this.passwordInput = '';
          this.firstNameInput = '';
          this.lastNameInput = '';
          this.authSuccessMsg =
            res?.message ||
            'Account created successfully. Please sign in with your credentials.';
        },
        error: (err) => this.handleError(err),
      });
  }

  private processAuthSuccess(
    accessToken: string,
    refreshToken: string,
    email: string
  ): void {
    const decoded = this.parseJwt(accessToken);
    if (!decoded) {
      clearPortalStorage();
      this.loading = false;
      this.errorMsg = 'Received invalid authentication token.';
      return;
    }

    sessionStorage.setItem(PORTAL_STORAGE_KEYS.accessToken, accessToken);
    if (refreshToken) {
      sessionStorage.setItem(PORTAL_STORAGE_KEYS.refreshToken, refreshToken);
    }

    this.applyDecodedClaims(decoded, email);
    sessionStorage.setItem(PORTAL_STORAGE_KEYS.userEmail, this.userEmail);

    this.isAuthenticated = true;
    this.loading = false;
    this.passwordInput = '';
    this.authSuccessMsg = '';
    this.loadActiveTabData();
  }

  private applyDecodedClaims(decoded: any, fallbackEmail: string): void {
    this.userEmail =
      fallbackEmail ||
      decoded?.email ||
      decoded?.[EMAIL_CLAIM_URI] ||
      '';
    this.userRole = this.extractRoleFromClaims(decoded);
    this.userTenantId = decoded?.organizationId || decoded?.tenant_id || '';
    this.currentUserId =
      decoded?.nameid || decoded?.sub || decoded?.[NAME_ID_CLAIM_URI] || '';
  }

  private extractRoleFromClaims(decoded: any): string {
    const rawRole = decoded?.role ?? decoded?.[ROLE_CLAIM_URI];
    if (Array.isArray(rawRole)) {
      const roles = rawRole
        .filter((r): r is string => typeof r === 'string' && r.trim().length > 0);
      return roles.length > 0 ? roles.join(', ') : 'User';
    }
    if (typeof rawRole === 'string' && rawRole.trim().length > 0) {
      return rawRole.trim();
    }
    return 'User';
  }

  private parseJwt(token: string): any {
    try {
      const parts = token.split('.');
      if (parts.length < 2) {
        return null;
      }
      let base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
      base64 = base64.padEnd(Math.ceil(base64.length / 4) * 4, '=');
      const jsonPayload = decodeURIComponent(
        window
          .atob(base64)
          .split('')
          .map((c) => '%' + ('00' + c.charCodeAt(0).toString(16)).slice(-2))
          .join('')
      );
      return JSON.parse(jsonPayload);
    } catch {
      return null;
    }
  }

  private isTokenExpired(decoded: any): boolean {
    if (!decoded || typeof decoded.exp !== 'number') {
      return true;
    }
    return decoded.exp * 1000 <= Date.now();
  }

  logout(): void {
    clearPortalStorage();
    this.tabLoadCancel$.next();

    this.isAuthenticated = false;
    this.loading = false;
    this.activeTab = 'dashboard';
    this.errorMsg = '';
    this.authSuccessMsg = '';
    this.isRegisterMode = false;
    this.mobileMenuOpen = false;

    this.emailInput = '';
    this.passwordInput = '';
    this.firstNameInput = '';
    this.lastNameInput = '';
    this.userEmail = '';
    this.userRole = '';
    this.userTenantId = '';
    this.currentUserId = '';

    this.workflowsAssigned = 0;
    this.workflowsCompleted = 0;
    this.completionRate = 0;
    this.lastUpdated = '';

    this.cases = [];
    this.selectedCase = null;
    this.newCaseTitle = '';
    this.newCaseDescription = '';
    this.newCaseNumber = '';
    this.newCaseClientId = '';
    this.newCaseLawyerId = '';
    this.newCaseDeadline = '';
    this.newTimelineNote = '';

    this.documents = [];
    this.selectedDocument = null;
    this.newDocumentTitle = '';
    this.newDocumentCategory = 'Contract';
    this.selectedFile = null;
    this.resetFileInput();

    this.searchQuery = '';
    this.searchTypeFilter = '';
    this.searchResults = [];
    this.hasSearched = false;

    this.auditLogs = [];
    this.auditActionFilter = '';
    this.auditTypeFilter = '';
    this.exportedLogs = '';
  }

  setTab(tab: string): void {
    this.tabLoadCancel$.next();
    this.activeTab = tab;
    this.mobileMenuOpen = false;
    this.errorMsg = '';
    this.hasSearched = false;

    if (this.isAuthenticated) {
      this.loadActiveTabData();
    }
  }

  loadActiveTabData(): void {
    this.tabLoadCancel$.next();
    this.loading = true;
    this.errorMsg = '';

    if (this.activeTab === 'dashboard') {
      this.apiService
        .getDashboardStats()
        .pipe(takeUntil(this.tabLoadCancel$))
        .subscribe({
          next: (res: any) => {
            this.workflowsAssigned = res.workflowsAssigned ?? 0;
            this.workflowsCompleted = res.workflowsCompleted ?? 0;
            this.completionRate = res.completionRate ?? 0;
            this.lastUpdated = res.lastUpdated ?? '';
            this.loading = false;
          },
          error: (err) => this.handleError(err),
        });
    } else if (this.activeTab === 'cases') {
      this.apiService
        .getCases()
        .pipe(takeUntil(this.tabLoadCancel$))
        .subscribe({
          next: (res: any) => {
            this.cases = Array.isArray(res) ? res : [];
            this.loading = false;
          },
          error: (err) => this.handleError(err),
        });
    } else if (this.activeTab === 'documents') {
      this.apiService
        .getDocuments()
        .pipe(takeUntil(this.tabLoadCancel$))
        .subscribe({
          next: (res: any) => {
            this.documents = Array.isArray(res) ? res : [];
            this.loading = false;
          },
          error: (err) => this.handleError(err),
        });
    } else if (this.activeTab === 'audit') {
      this.loadAuditLogs();
    } else {
      this.loading = false;
    }
  }

  getBarHeight(value: number): number {
    const safeVal = Math.max(0, value || 0);
    const maxVal = Math.max(
      this.workflowsAssigned || 0,
      this.workflowsCompleted || 0,
      1
    );
    if (safeVal === 0) {
      return 8;
    }
    return Math.min(180, Math.max(16, Math.round((safeVal / maxVal) * 180)));
  }

  selectCase(kase: any): void {
    this.errorMsg = '';
    this.selectedCase = kase;

    this.apiService
      .getCaseDetails(kase.id)
      .pipe(takeUntil(this.tabLoadCancel$))
      .subscribe({
        next: (details: any) => {
          this.selectedCase = details;
        },
        error: (err) => this.handleError(err),
      });
  }

  createCase(): void {
    this.errorMsg = '';
    const title = this.newCaseTitle.trim();
    const caseNumber = this.newCaseNumber.trim();
    if (!title || !caseNumber) {
      this.errorMsg = 'Title and Case Number are required.';
      return;
    }

    const clientIdInput = this.newCaseClientId.trim();
    const lawyerIdInput = this.newCaseLawyerId.trim();
    if (clientIdInput && !GUID_REGEX.test(clientIdInput)) {
      this.errorMsg = 'Client ID must be a valid GUID.';
      return;
    }
    if (lawyerIdInput && !GUID_REGEX.test(lawyerIdInput)) {
      this.errorMsg = 'Assigned Lawyer ID must be a valid GUID.';
      return;
    }

    const fallbackId = this.currentUserId || EMPTY_GUID;
    const caseData = {
      title,
      description: this.newCaseDescription.trim(),
      caseNumber,
      clientId: clientIdInput || fallbackId,
      assignedLawyerId: lawyerIdInput || fallbackId,
      deadline: this.newCaseDeadline
        ? new Date(this.newCaseDeadline).toISOString()
        : null,
    };

    this.loading = true;
    this.apiService.createCase(caseData).subscribe({
      next: () => {
        this.newCaseTitle = '';
        this.newCaseDescription = '';
        this.newCaseNumber = '';
        this.newCaseClientId = '';
        this.newCaseLawyerId = '';
        this.newCaseDeadline = '';
        this.loadActiveTabData();
      },
      error: (err) => this.handleError(err),
    });
  }

  addCaseNote(): void {
    this.errorMsg = '';
    const noteText = this.newTimelineNote.trim();
    if (!this.selectedCase || !noteText) {
      return;
    }

    this.loading = true;
    this.apiService.addCaseNote(this.selectedCase.id, noteText).subscribe({
      next: (note: any) => {
        if (!this.selectedCase.timelineEntries) {
          this.selectedCase.timelineEntries = [];
        }
        this.selectedCase.timelineEntries.push(note);
        this.newTimelineNote = '';
        this.loading = false;
      },
      error: (err) => this.handleError(err),
    });
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.selectedFile = input.files?.[0] ?? null;
  }

  uploadDocument(): void {
    this.errorMsg = '';
    const title = this.newDocumentTitle.trim();
    if (!title || !this.selectedFile) {
      this.errorMsg = 'Document title and file are required.';
      return;
    }

    this.loading = true;
    const formData = new FormData();
    formData.append('file', this.selectedFile);
    formData.append('title', title);
    formData.append('category', this.newDocumentCategory);

    this.apiService.uploadDocument(formData).subscribe({
      next: () => {
        this.newDocumentTitle = '';
        this.selectedFile = null;
        this.resetFileInput();
        this.loadActiveTabData();
      },
      error: (err) => this.handleError(err),
    });
  }

  private resetFileInput(): void {
    if (this.fileInput?.nativeElement) {
      this.fileInput.nativeElement.value = '';
    }
  }

  selectDocument(doc: any): void {
    this.errorMsg = '';
    this.selectedDocument = doc;

    this.apiService
      .getDocumentVersions(doc.id)
      .pipe(takeUntil(this.tabLoadCancel$))
      .subscribe({
        next: (versions: any) => {
          if (this.selectedDocument?.id === doc.id) {
            this.selectedDocument = {
              ...doc,
              versions: Array.isArray(versions) ? versions : [],
            };
          }
        },
        error: (err) => this.handleError(err),
      });
  }

  downloadDocument(docId: string, event?: Event): void {
    event?.stopPropagation();
    this.errorMsg = '';
    this.loading = true;

    const matchingDoc =
      this.selectedDocument?.id === docId
        ? this.selectedDocument
        : this.documents.find((d) => d.id === docId);
    const fileName =
      matchingDoc?.currentVersion?.fileName ||
      matchingDoc?.versions?.[0]?.fileName ||
      matchingDoc?.title ||
      `document-${docId}`;

    this.apiService.downloadDocument(docId).subscribe({
      next: (blob: Blob) => {
        this.loading = false;
        const url = window.URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = fileName;
        a.click();
        window.URL.revokeObjectURL(url);
      },
      error: (err) => this.handleError(err),
    });
  }

  onSearchQueryChange(): void {
    this.hasSearched = false;
  }

  runSearch(): void {
    this.errorMsg = '';
    const query = this.searchQuery.trim();
    if (!query) {
      return;
    }

    this.loading = true;
    this.apiService.search(query, this.searchTypeFilter).subscribe({
      next: (res: any) => {
        this.searchResults = Array.isArray(res) ? res : [];
        this.hasSearched = true;
        this.loading = false;
      },
      error: (err) => this.handleError(err),
    });
  }

  loadAuditLogs(): void {
    this.tabLoadCancel$.next();
    this.loading = true;
    this.errorMsg = '';

    const filters = {
      action: this.auditActionFilter,
      entityType: this.auditTypeFilter,
    };

    this.apiService
      .getAuditLogs(filters)
      .pipe(takeUntil(this.tabLoadCancel$))
      .subscribe({
        next: (res: any) => {
          this.auditLogs = Array.isArray(res) ? res : [];
          this.loading = false;
        },
        error: (err) => this.handleError(err),
      });
  }

  exportAuditLogs(format: string): void {
    this.loading = true;
    this.errorMsg = '';

    const normalizedFormat = format.toLowerCase() === 'csv' ? 'csv' : 'json';
    const filters = {
      action: this.auditActionFilter,
      entityType: this.auditTypeFilter,
    };

    this.apiService.exportAuditLogs(normalizedFormat, filters).subscribe({
      next: (res: string) => {
        this.exportedLogs = res;
        const mimeType =
          normalizedFormat === 'csv'
            ? 'text/csv;charset=utf-8'
            : 'application/json;charset=utf-8';
        const blob = new Blob([res], { type: mimeType });
        const url = window.URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `audit-export.${normalizedFormat}`;
        a.click();
        window.URL.revokeObjectURL(url);
        this.loadAuditLogs();
      },
      error: (err) => this.handleError(err),
    });
  }

  private handleError(err: any): void {
    this.loading = false;
    if (err.status === 0) {
      this.errorMsg = `Unable to connect to Gateway API (${environment.gatewayUrl}). Please ensure backend services are running.`;
    } else if (err.status === 401) {
      this.errorMsg =
        'Unauthorized (401). Invalid credentials or expired session.';
    } else if (err.status === 403) {
      this.errorMsg =
        'Forbidden. Your current role does not have authorization to view this resource.';
    } else if (err.status === 429) {
      this.errorMsg =
        'Too many requests. You have been rate limited by the API Gateway.';
    } else {
      this.errorMsg = this.extractErrorMessage(err);
    }
  }

  private extractErrorMessage(err: any): string {
    let payload = err?.error;

    if (typeof payload === 'string') {
      const trimmed = payload.trim();
      if (!trimmed) {
        return err?.message || 'An unexpected error occurred.';
      }
      try {
        payload = JSON.parse(trimmed);
      } catch {
        return trimmed;
      }
    }

    if (Array.isArray(payload)) {
      const messages = payload
        .map((item: any) => item?.description || item?.message || item?.code)
        .filter((msg): msg is string => typeof msg === 'string' && msg.length > 0);
      if (messages.length > 0) {
        return messages.join(' ');
      }
    }

    return (
      payload?.detail ||
      payload?.message ||
      payload?.Message ||
      payload?.title ||
      err?.message ||
      'An unexpected error occurred.'
    );
  }
}
