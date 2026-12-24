import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { NotificationItem } from '../models';
import { apiUrl, GATEWAY_URL } from './api-config';
import { queryParams } from './http-params';

@Injectable({ providedIn: 'root' })
export class NotificationsApi {
  private readonly http = inject(HttpClient);
  private readonly base = apiUrl(inject(GATEWAY_URL), '/api/v1/notifications');

  list(from?: number, size?: number): Observable<NotificationItem[]> {
    return this.http.get<NotificationItem[]>(this.base, { params: queryParams({ from, size }) });
  }

  /** Counted by the service, because the list on screen holds only some of them. */
  unreadCount(): Observable<{ count: number }> {
    return this.http.get<{ count: number }>(`${this.base}/unread-count`);
  }

  markRead(id: string): Observable<NotificationItem> {
    return this.http.post<NotificationItem>(`${this.base}/${id}/read`, {});
  }
}
