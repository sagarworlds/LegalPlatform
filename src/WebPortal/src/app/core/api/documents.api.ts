import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { DocumentSummary, DocumentVersion, UploadResult } from '../models';
import { apiUrl, GATEWAY_URL } from './api-config';
import { unwrapBlobErrors } from './blob-errors';
import { queryParams } from './http-params';

@Injectable({ providedIn: 'root' })
export class DocumentsApi {
  private readonly http = inject(HttpClient);
  private readonly base = apiUrl(inject(GATEWAY_URL), '/api/v1/documents');

  list(from?: number, size?: number): Observable<DocumentSummary[]> {
    return this.http.get<DocumentSummary[]>(this.base, { params: queryParams({ from, size }) });
  }

  get(documentId: string): Observable<DocumentSummary> {
    return this.http.get<DocumentSummary>(`${this.base}/${documentId}/metadata`);
  }

  versions(documentId: string): Observable<DocumentVersion[]> {
    return this.http.get<DocumentVersion[]>(`${this.base}/${documentId}/versions`);
  }

  /** The title and category travel in the multipart body, which is where the service reads them from. */
  upload(file: File, title: string, category: string): Observable<UploadResult> {
    const form = new FormData();
    form.append('file', file);
    form.append('title', title);
    form.append('category', category);
    return this.http.post<UploadResult>(this.base, form);
  }

  uploadVersion(documentId: string, file: File, changeComment: string): Observable<UploadResult> {
    const form = new FormData();
    form.append('file', file);
    form.append('changeComment', changeComment);
    return this.http.post<UploadResult>(`${this.base}/${documentId}/versions`, form);
  }

  /** Downloads the given version, or the current one. The call needs the bearer token, so it cannot be a plain link. */
  download(documentId: string, versionId?: string): Observable<Blob> {
    const path = versionId ? `${documentId}/versions/${versionId}/download` : `${documentId}/download`;
    return this.http.get(`${this.base}/${path}`, { responseType: 'blob' }).pipe(unwrapBlobErrors());
  }
}
