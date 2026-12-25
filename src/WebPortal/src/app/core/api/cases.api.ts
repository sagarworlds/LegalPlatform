import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { CaseDetail, CaseSummary, CreateCaseRequest, TimelineEntry } from '../models';
import { apiUrl, GATEWAY_URL } from './api-config';
import { queryParams } from './http-params';

@Injectable({ providedIn: 'root' })
export class CasesApi {
  private readonly http = inject(HttpClient);
  private readonly base = apiUrl(inject(GATEWAY_URL), '/api/v1/cases');

  list(from?: number, size?: number): Observable<CaseSummary[]> {
    return this.http.get<CaseSummary[]>(this.base, { params: queryParams({ from, size }) });
  }

  get(id: string): Observable<CaseDetail> {
    return this.http.get<CaseDetail>(`${this.base}/${id}`);
  }

  create(request: CreateCaseRequest): Observable<CaseDetail> {
    return this.http.post<CaseDetail>(this.base, request);
  }

  addNote(caseId: string, eventDescription: string): Observable<TimelineEntry> {
    return this.http.post<TimelineEntry>(`${this.base}/${caseId}/notes`, { eventDescription });
  }
}
