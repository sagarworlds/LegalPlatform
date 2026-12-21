import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import {
  CreateTemplateRequest,
  StartWorkflowRequest,
  WorkflowInstanceDetail,
  WorkflowInstanceSummary,
  WorkflowTemplate,
} from '../models';
import { apiUrl, GATEWAY_URL } from './api-config';
import { queryParams } from './http-params';

export interface InstanceListOptions {
  status?: string;
  /** Only pending workflows waiting on a role the signed-in user holds. */
  mine?: boolean;
  from?: number;
  size?: number;
}

@Injectable({ providedIn: 'root' })
export class WorkflowsApi {
  private readonly http = inject(HttpClient);
  private readonly base = apiUrl(inject(GATEWAY_URL), '/api/v1/workflows');

  templates(): Observable<WorkflowTemplate[]> {
    return this.http.get<WorkflowTemplate[]>(`${this.base}/templates`);
  }

  createTemplate(request: CreateTemplateRequest): Observable<WorkflowTemplate> {
    return this.http.post<WorkflowTemplate>(`${this.base}/templates`, request);
  }

  instances(options: InstanceListOptions = {}): Observable<WorkflowInstanceSummary[]> {
    return this.http.get<WorkflowInstanceSummary[]>(`${this.base}/instances`, { params: queryParams({ ...options }) });
  }

  instance(id: string): Observable<WorkflowInstanceDetail> {
    return this.http.get<WorkflowInstanceDetail>(`${this.base}/instances/${id}`);
  }

  start(request: StartWorkflowRequest): Observable<WorkflowInstanceDetail> {
    return this.http.post<WorkflowInstanceDetail>(`${this.base}/instances`, request);
  }

  approve(id: string, comments: string): Observable<WorkflowInstanceDetail> {
    return this.http.post<WorkflowInstanceDetail>(`${this.base}/instances/${id}/approve`, { comments });
  }

  reject(id: string, comments: string): Observable<WorkflowInstanceDetail> {
    return this.http.post<WorkflowInstanceDetail>(`${this.base}/instances/${id}/reject`, { comments });
  }
}
