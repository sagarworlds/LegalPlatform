import { DatePipe } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { NotificationsApi } from '../../core/api/notifications.api';
import { describeHttpError } from '../../core/http-error';
import { NotificationItem } from '../../core/models';
import { PagedList } from '../../core/paging';
import { ErrorBannerComponent } from '../../shared/error-banner.component';

@Component({
  selector: 'app-notifications',
  standalone: true,
  imports: [DatePipe, ErrorBannerComponent],
  templateUrl: './notifications.component.html',
})
export class NotificationsComponent implements OnInit {
  private readonly api = inject(NotificationsApi);

  protected readonly error = signal('');
  protected readonly list = new PagedList<NotificationItem>(
    (from, size) => this.api.list(from, size),
    (error) => this.error.set(describeHttpError(error)),
  );
  /** Null until the service has said; showing 0 before that would be a wrong number. */
  protected readonly unread = signal<number | null>(null);

  ngOnInit(): void {
    this.list.reload();
    this.countUnread();
  }

  protected loadMore(): void {
    this.error.set('');
    this.list.loadMore();
  }

  protected markRead(notification: NotificationItem): void {
    this.error.set('');

    this.api.markRead(notification.id).subscribe({
      next: (updated) => {
        this.list.replace(updated);
        this.countUnread();
      },
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }

  private countUnread(): void {
    this.api.unreadCount().subscribe({
      next: ({ count }) => this.unread.set(count),
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }
}
