import { Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';

export interface LoginPayload {
  email: string;
  password: string;
}

export interface RegisterPayload {
  email: string;
  password: string;
  firstName?: string;
  lastName?: string;
  organizationId?: string | null;
}

export interface AuditFilters {
  action?: string;
  entityType?: string;
  entityId?: string;
}

@Injectable({
  providedIn: 'root',
})
export class ApiService {
  private readonly baseUrl = environment.gatewayUrl;

  constructor(private http: HttpClient) {}

  login(credentials: LoginPayload): Observable<any> {
    return this.http.post(`${this.baseUrl}/api/v1/identity/login`, credentials);
  }

  register(user: RegisterPayload): Observable<any> {
    return this.http.post(`${this.baseUrl}/api/v1/identity/register`, user);
  }

  refreshToken(accessToken: string, refreshToken: string): Observable<any> {
    return this.http.post(`${this.baseUrl}/api/v1/identity/refresh`, {
      accessToken,
      refreshToken,
    });
  }

  getDashboardStats(): Observable<any> {
    return this.http.get(`${this.baseUrl}/api/v1/reports/dashboard`);
  }

  getCases(): Observable<any> {
    return this.http.get(`${this.baseUrl}/api/v1/cases`);
  }

  getCaseDetails(id: string): Observable<any> {
    return this.http.get(`${this.baseUrl}/api/v1/cases/${encodeURIComponent(id)}`);
  }

  createCase(caseData: any): Observable<any> {
    return this.http.post(`${this.baseUrl}/api/v1/cases`, caseData);
  }

  addCaseNote(caseId: string, note: string): Observable<any> {
    return this.http.post(
      `${this.baseUrl}/api/v1/cases/${encodeURIComponent(caseId)}/notes`,
      { eventDescription: note }
    );
  }

  getDocuments(): Observable<any> {
    return this.http.get(`${this.baseUrl}/api/v1/documents`);
  }

  getDocumentVersions(id: string): Observable<any> {
    return this.http.get(
      `${this.baseUrl}/api/v1/documents/${encodeURIComponent(id)}/versions`
    );
  }

  downloadDocument(id: string): Observable<Blob> {
    return this.http.get(
      `${this.baseUrl}/api/v1/documents/${encodeURIComponent(id)}/download`,
      { responseType: 'blob' }
    );
  }

  uploadDocument(formData: FormData): Observable<any> {
    return this.http.post(`${this.baseUrl}/api/v1/documents`, formData);
  }

  search(query: string, type?: string): Observable<any> {
    let params = new HttpParams().set('q', query);
    if (type) {
      params = params.set('type', type);
    }
    return this.http.get(`${this.baseUrl}/api/v1/search`, { params });
  }

  getAuditLogs(filters: AuditFilters = {}): Observable<any> {
    let params = new HttpParams();
    if (filters.action) {
      params = params.set('action', filters.action);
    }
    if (filters.entityType) {
      params = params.set('entityType', filters.entityType);
    }
    if (filters.entityId) {
      params = params.set('entityId', filters.entityId);
    }
    return this.http.get(`${this.baseUrl}/api/v1/audit`, { params });
  }

  exportAuditLogs(format: string, filters: AuditFilters = {}): Observable<string> {
    return this.http.post(
      `${this.baseUrl}/api/v1/audit/export`,
      {
        format,
        action: filters.action || null,
        entityType: filters.entityType || null,
        entityId: filters.entityId || null,
      },
      { responseType: 'text' }
    );
  }
}
