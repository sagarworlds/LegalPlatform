import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { SearchItem } from '../models';
import { apiUrl, GATEWAY_URL } from './api-config';
import { queryParams } from './http-params';

@Injectable({ providedIn: 'root' })
export class SearchApi {
  private readonly http = inject(HttpClient);
  private readonly base = apiUrl(inject(GATEWAY_URL), '/api/v1/search');

  search(text: string, options: { type?: string; from?: number; size?: number } = {}): Observable<SearchItem[]> {
    return this.http.get<SearchItem[]>(this.base, { params: queryParams({ q: text, ...options }) });
  }
}
