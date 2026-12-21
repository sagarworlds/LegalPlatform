import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { AuditApi } from '../../core/api/audit.api';
import { FileDownloader } from '../../core/file-downloader';
import { anAuditLog } from '../../testing/fixtures';
import { all, settle, setValue, text } from '../../testing/helpers';
import { AuditComponent } from './audit.component';

describe('AuditComponent', () => {
  let fixture: ComponentFixture<AuditComponent>;
  let api: jasmine.SpyObj<AuditApi>;
  let downloader: jasmine.SpyObj<FileDownloader>;

  const logs = (count: number, prefix = 'a') => Array.from({ length: count }, (_, i) => anAuditLog({ id: `${prefix}${i}` }));
  const exportButton = () => all(fixture, 'button').find((b) => b.textContent?.includes('Export')) as HTMLButtonElement;
  const refreshButton = () => all(fixture, 'button').find((b) => b.textContent?.trim() === 'Refresh') as HTMLButtonElement;
  const loadMoreButton = () => all(fixture, 'button').find((b) => b.textContent?.trim() === 'Load more');

  async function create(first = logs(2)) {
    api = jasmine.createSpyObj<AuditApi>('AuditApi', ['query', 'exportCsv']);
    api.query.and.returnValue(of(first));
    downloader = jasmine.createSpyObj<FileDownloader>('FileDownloader', ['save']);
    TestBed.configureTestingModule({
      imports: [AuditComponent],
      providers: [
        { provide: AuditApi, useValue: api },
        { provide: FileDownloader, useValue: downloader },
      ],
    });
    fixture = TestBed.createComponent(AuditComponent);
    await settle(fixture);
  }

  it('shows the newest records without any filter', async () => {
    await create();

    expect(api.query).toHaveBeenCalledOnceWith({ action: undefined, entityType: undefined }, 0, 100);
    expect(all(fixture, '[data-testid=audit-row]').length).toBe(2);
  });

  it('says so when nothing matches', async () => {
    await create([]);

    expect(text(fixture, '[data-testid=empty]')).toContain('No audit records match.');
  });

  it('marks failures differently from successes', async () => {
    await create([anAuditLog({ outcome: 'Success' }), anAuditLog({ id: 'a2', outcome: 'Failure' })]);

    const outcomes = all(fixture, '[data-testid=audit-row] td:nth-child(4)');
    expect(outcomes[0].classList).toContain('text-emerald-500');
    expect(outcomes[1].classList).toContain('text-rose-500');
  });

  it('restarts from the first record when a filter changes', async () => {
    await create();

    await setValue(fixture, '#audit-action', 'Login');
    await setValue(fixture, '#audit-entity', 'User');

    expect(api.query.calls.argsFor(1)).toEqual([{ action: 'Login', entityType: undefined }, 0, 100]);
    expect(api.query.calls.mostRecent().args).toEqual([{ action: 'Login', entityType: 'User' }, 0, 100]);
  });

  it('replaces the rows shown when a filter changes instead of adding to them', async () => {
    await create(logs(3, 'old'));
    api.query.and.returnValue(of([anAuditLog({ id: 'login-1', action: 'Login' })]));

    await setValue(fixture, '#audit-action', 'Login');

    expect(all(fixture, '[data-testid=audit-row]').length).toBe(1);
    expect(text(fixture, '[data-testid=audit-row]')).toContain('Login');
  });

  it('refreshes from the newest record with the current filters', async () => {
    await create(logs(100, 'a'));
    await setValue(fixture, '#audit-action', 'Login');
    api.query.and.returnValue(of([anAuditLog({ id: 'fresh', action: 'Login' })]));

    refreshButton().click();
    await settle(fixture);

    expect(api.query.calls.mostRecent().args).toEqual([{ action: 'Login', entityType: undefined }, 0, 100]);
    expect(all(fixture, '[data-testid=audit-row]').length).toBe(1);
  });

  describe('paging', () => {
    it('offers "Load more" after a full page and appends the next', async () => {
      await create(logs(100, 'a'));
      api.query.and.returnValue(of(logs(10, 'b')));

      loadMoreButton()!.click();
      await settle(fixture);

      expect(api.query.calls.mostRecent().args[1]).toBe(100);
      expect(all(fixture, '[data-testid=audit-row]').length).toBe(110);
      expect(loadMoreButton()).toBeUndefined();
    });

    it('does not offer it after a short page', async () => {
      await create(logs(99));

      expect(loadMoreButton()).toBeUndefined();
    });
  });

  describe('export', () => {
    it('exports with the active filters and saves a dated CSV, without reloading the list', async () => {
      await create();
      const csv = new Blob(['a,b']);
      api.exportCsv.and.returnValue(of(csv));
      await setValue(fixture, '#audit-action', 'Login');

      exportButton().click();
      await settle(fixture);

      expect(api.exportCsv).toHaveBeenCalledOnceWith({ action: 'Login', entityType: undefined });
      const [saved, name] = downloader.save.calls.mostRecent().args;
      expect(saved).toBe(csv);
      expect(name).toMatch(/^audit-export-\d{4}-\d{2}-\d{2}\.csv$/);
      // Initial load plus the one for the filter change; the export's own audit record arrives later, via "Refresh".
      expect(api.query.calls.count()).toBe(2);
    });

    it('shows the reason when the export is refused and saves nothing', async () => {
      await create();
      api.exportCsv.and.returnValue(
        throwError(() => new HttpErrorResponse({ status: 400, error: { title: 'Too many records to export', detail: 'Narrow the filters.' } })),
      );

      exportButton().click();
      await settle(fixture);

      expect(text(fixture, '[role=alert]')).toContain('Narrow the filters.');
      expect(downloader.save).not.toHaveBeenCalled();
      expect(exportButton().disabled).toBeFalse();
    });
  });

  it('shows a permission message for a user who may not read the trail', async () => {
    api = jasmine.createSpyObj<AuditApi>('AuditApi', ['query', 'exportCsv']);
    api.query.and.returnValue(throwError(() => new HttpErrorResponse({ status: 403 })));
    TestBed.configureTestingModule({
      imports: [AuditComponent],
      providers: [{ provide: AuditApi, useValue: api }, { provide: FileDownloader, useValue: jasmine.createSpyObj('FileDownloader', ['save']) }],
    });
    fixture = TestBed.createComponent(AuditComponent);
    await settle(fixture);

    expect(text(fixture, '[role=alert]')).toContain('permission');
  });
});
