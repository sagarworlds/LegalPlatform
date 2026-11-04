import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { NotificationItem } from '../models';
import { apiUrl, GATEWAY_URL } from './api-config';

@Injectable({ providedIn: 'root' })
export class NotificationsApi {
  private readonly http = inject(HttpClient);
  private readonly base = apiUrl(inject(GATEWAY_URL), '/api/v1/notifications');

  list(): Observable<NotificationItem[]> {
    return this.http.get<NotificationItem[]>(this.base);
  }

  markRead(id: string): Observable<NotificationItem> {
    return this.http.post<NotificationItem>(`${this.base}/${id}/read`, {});
  }
}
