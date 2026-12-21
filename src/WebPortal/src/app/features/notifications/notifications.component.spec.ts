import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { NotificationsApi } from '../../core/api/notifications.api';
import { aNotification } from '../../testing/fixtures';
import { all, click, settle, text } from '../../testing/helpers';
import { NotificationsComponent } from './notifications.component';

describe('NotificationsComponent', () => {
  let fixture: ComponentFixture<NotificationsComponent>;
  let api: jasmine.SpyObj<NotificationsApi>;

  async function create(items = [aNotification(), aNotification({ id: 'n2', subject: 'Old news', isRead: true })]) {
    api = jasmine.createSpyObj<NotificationsApi>('NotificationsApi', ['list', 'markRead']);
    api.list.and.returnValue(of(items));
    TestBed.configureTestingModule({ imports: [NotificationsComponent], providers: [{ provide: NotificationsApi, useValue: api }] });
    fixture = TestBed.createComponent(NotificationsComponent);
    await settle(fixture);
  }

  it('lists notifications and counts the unread ones', async () => {
    await create();

    expect(all(fixture, '[data-testid=notification]').length).toBe(2);
    expect(text(fixture, '[data-testid=unread]')).toBe('1 unread');
  });

  it('offers "Mark read" only on unread notifications', async () => {
    await create();

    const rows = all(fixture, '[data-testid=notification]');
    expect(rows[0].textContent).toContain('Mark read');
    expect(rows[1].textContent).not.toContain('Mark read');
  });

  it('marks a notification read and updates the count', async () => {
    await create();
    api.markRead.and.returnValue(of(aNotification({ isRead: true })));

    click(fixture, '[data-testid=notification] button');

    expect(api.markRead).toHaveBeenCalledOnceWith('n1');
    expect(text(fixture, '[data-testid=unread]')).toBe('0 unread');
    expect(text(fixture, '[data-testid=notification]')).not.toContain('Mark read');
  });

  it('leaves the notification unread and says why when marking fails', async () => {
    await create();
    api.markRead.and.returnValue(throwError(() => new HttpErrorResponse({ status: 404 })));

    click(fixture, '[data-testid=notification] button');

    expect(text(fixture, '[role=alert]')).toContain('could not be found');
    expect(text(fixture, '[data-testid=unread]')).toBe('1 unread');
  });

  it('says so when there are none', async () => {
    await create([]);

    expect(text(fixture, '[data-testid=empty]')).toBe('You have no notifications.');
  });
});
