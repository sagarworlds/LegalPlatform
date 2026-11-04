import { DatePipe } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuditApi } from '../../core/api/audit.api';
import { FileDownloader } from '../../core/file-downloader';
import { describeHttpError } from '../../core/http-error';
import { AuditFilters, AuditLog } from '../../core/models';
import { ErrorBannerComponent } from '../../shared/error-banner.component';
import { ShortIdPipe } from '../../shared/short-id.pipe';

/** Actions and entity types the services record, for the filter lists. */
export const AUDIT_ACTIONS = [
  'Register', 'Login', 'RefreshToken', 'AssignRoles', 'AssignOrganization', 'Create', 'AddNote',
  'Upload', 'UploadVersion', 'Download', 'DownloadVersion', 'Export',
] as const;
export const AUDIT_ENTITY_TYPES = ['User', 'Case', 'CaseTimeline', 'Document', 'DocumentVersion', 'AuditLog'] as const;

export const AUDIT_PAGE_SIZE = 100;

@Component({
  selector: 'app-audit',
  standalone: true,
  imports: [FormsModule, DatePipe, ErrorBannerComponent, ShortIdPipe],
  templateUrl: './audit.component.html',
})
export class AuditComponent implements OnInit {
  private readonly api = inject(AuditApi);
  private readonly downloader = inject(FileDownloader);

  protected readonly actions = AUDIT_ACTIONS;
  protected readonly entityTypes = AUDIT_ENTITY_TYPES;
  protected readonly logs = signal<AuditLog[]>([]);
  protected readonly hasMore = signal(false);
  protected readonly loading = signal(true);
  protected readonly exporting = signal(false);
  protected readonly error = signal('');

  protected action = '';
  protected entityType = '';

  ngOnInit(): void {
    this.reload();
  }

  /**
   * Starts again from the newest record with the current filters. Records reach the trail asynchronously (services
   * publish them on the event bus), so a new action can take a moment to appear.
   */
  protected reload(): void {
    this.logs.set([]);
    this.fetch(0);
  }

  protected loadMore(): void {
    this.fetch(this.logs().length);
  }

  protected exportCsv(): void {
    this.exporting.set(true);
    this.error.set('');

    this.api.exportCsv(this.filters()).subscribe({
      next: (blob) => {
        this.downloader.save(blob, `audit-export-${new Date().toISOString().slice(0, 10)}.csv`);
        this.exporting.set(false);
        // No reload here: the export's own audit record reaches the trail through the event bus a moment later, so an
        // immediate reload would not show it yet and would only throw away how far the user had paged. "Refresh" shows it.
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.exporting.set(false);
      },
    });
  }

  private fetch(from: number): void {
    this.loading.set(true);
    this.error.set('');

    this.api.query(this.filters(), from, AUDIT_PAGE_SIZE).subscribe({
      next: (page) => {
        this.logs.update((existing) => [...existing, ...page]);
        this.hasMore.set(page.length === AUDIT_PAGE_SIZE);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.loading.set(false);
      },
    });
  }

  private filters(): AuditFilters {
    return { action: this.action || undefined, entityType: this.entityType || undefined };
  }
}
