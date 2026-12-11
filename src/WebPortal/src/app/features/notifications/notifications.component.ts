import { DatePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { NotificationsApi } from '../../core/api/notifications.api';
import { describeHttpError } from '../../core/http-error';
import { NotificationItem } from '../../core/models';
import { ErrorBannerComponent } from '../../shared/error-banner.component';

@Component({
  selector: 'app-notifications',
  standalone: true,
  imports: [DatePipe, ErrorBannerComponent],
  templateUrl: './notifications.component.html',
})
export class NotificationsComponent implements OnInit {
  private readonly api = inject(NotificationsApi);

  protected readonly notifications = signal<NotificationItem[]>([]);
  protected readonly unread = computed(() => this.notifications().filter((n) => !n.isRead).length);
  protected readonly loading = signal(true);
  protected readonly error = signal('');

  ngOnInit(): void {
    this.api.list().subscribe({
      next: (notifications) => {
        this.notifications.set(notifications);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.loading.set(false);
      },
    });
  }

  protected markRead(notification: NotificationItem): void {
    this.error.set('');

    this.api.markRead(notification.id).subscribe({
      next: (updated) => this.notifications.update((all) => all.map((n) => (n.id === updated.id ? updated : n))),
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }
}
