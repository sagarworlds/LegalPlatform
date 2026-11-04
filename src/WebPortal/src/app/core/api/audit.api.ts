import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { AuditFilters, AuditLog } from '../models';
import { apiUrl, GATEWAY_URL } from './api-config';
import { unwrapBlobErrors } from './blob-errors';
import { queryParams } from './http-params';

@Injectable({ providedIn: 'root' })
export class AuditApi {
  private readonly http = inject(HttpClient);
  private readonly base = apiUrl(inject(GATEWAY_URL), '/api/v1/audit');

  query(filters: AuditFilters, from = 0, size = 100): Observable<AuditLog[]> {
    return this.http.get<AuditLog[]>(this.base, { params: queryParams({ ...filters, from, size }) });
  }

  /** The matching records as a CSV file. The export itself is recorded in the audit trail. */
  exportCsv(filters: AuditFilters): Observable<Blob> {
    return this.http.post(`${this.base}/export`, { format: 'csv', ...filters }, { responseType: 'blob' }).pipe(unwrapBlobErrors());
  }
}
