import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DocumentsApi } from '../../core/api/documents.api';
import { AuthService } from '../../core/auth.service';
import { FileDownloader } from '../../core/file-downloader';
import { describeHttpError } from '../../core/http-error';
import { DocumentSummary, DocumentVersion, UploaderRoles } from '../../core/models';
import { PagedList } from '../../core/paging';
import { ErrorBannerComponent } from '../../shared/error-banner.component';
import { ShortIdPipe } from '../../shared/short-id.pipe';

export const DOCUMENT_CATEGORIES = ['Contract', 'Pleading', 'Evidence', 'Correspondence', 'Other'] as const;

/** The largest file the service accepts (UploadRules.MaxFileBytes). Checked here too, so it is not sent only to be refused. */
export const MAX_UPLOAD_BYTES = 25 * 1024 * 1024;
const TOO_LARGE = 'Files can be at most 25 MB.';

@Component({
  selector: 'app-documents',
  standalone: true,
  imports: [FormsModule, DatePipe, DecimalPipe, ErrorBannerComponent, ShortIdPipe],
  templateUrl: './documents.component.html',
})
export class DocumentsComponent implements OnInit {
  private readonly api = inject(DocumentsApi);
  private readonly downloader = inject(FileDownloader);
  private readonly auth = inject(AuthService);

  protected readonly categories = DOCUMENT_CATEGORIES;
  protected readonly canUpload = computed(() => this.auth.hasAnyRole(UploaderRoles));
  protected readonly error = signal('');
  protected readonly list = new PagedList<DocumentSummary>(
    (from, size) => this.api.list(from, size),
    (error) => this.error.set(describeHttpError(error)),
  );
  protected readonly selected = signal<DocumentSummary | null>(null);
  protected readonly versions = signal<DocumentVersion[]>([]);
  protected readonly saving = signal(false);

  protected title = '';
  protected category: string = DOCUMENT_CATEGORIES[0];
  protected file: File | null = null;
  protected changeComment = '';
  protected versionFile: File | null = null;

  ngOnInit(): void {
    this.list.reload();
  }

  protected loadMore(): void {
    this.error.set('');
    this.list.loadMore();
  }

  protected onFileChosen(event: Event): void {
    this.file = (event.target as HTMLInputElement).files?.item(0) ?? null;
  }

  protected onVersionFileChosen(event: Event): void {
    this.versionFile = (event.target as HTMLInputElement).files?.item(0) ?? null;
  }

  protected select(document: DocumentSummary): void {
    this.selected.set(document);
    this.versions.set([]);
    this.error.set('');

    this.api.versions(document.id).subscribe({
      next: (versions) => this.versions.set(versions),
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }

  protected upload(fileInput: HTMLInputElement): void {
    if (!this.title.trim() || !this.file) {
      this.error.set('A title and a file are required.');
      return;
    }
    if (this.file.size > MAX_UPLOAD_BYTES) {
      this.error.set(TOO_LARGE);
      return;
    }

    this.saving.set(true);
    this.error.set('');

    this.api.upload(this.file, this.title.trim(), this.category).subscribe({
      next: (result) => {
        this.title = '';
        this.file = null;
        fileInput.value = '';
        this.saving.set(false);
        this.showNew(result.documentId);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.saving.set(false);
      },
    });
  }

  protected uploadVersion(fileInput: HTMLInputElement): void {
    const current = this.selected();
    if (!current || !this.versionFile) {
      this.error.set('Choose the file for the new version.');
      return;
    }
    if (this.versionFile.size > MAX_UPLOAD_BYTES) {
      this.error.set(TOO_LARGE);
      return;
    }

    this.saving.set(true);
    this.error.set('');

    this.api.uploadVersion(current.id, this.versionFile, this.changeComment.trim()).subscribe({
      next: () => {
        this.changeComment = '';
        this.versionFile = null;
        fileInput.value = '';
        this.saving.set(false);
        this.refresh(current.id);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.saving.set(false);
      },
    });
  }

  /** Downloads the given version, or the current one when none is given. */
  protected download(document: DocumentSummary, version?: DocumentVersion): void {
    this.error.set('');

    this.api.download(document.id, version?.versionId).subscribe({
      next: (blob) => this.downloader.save(blob, (version ?? document.currentVersion)?.fileName ?? document.title),
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }

  /** A new document is the newest, so it is on the first page: shows that page and selects it. */
  private showNew(documentId: string): void {
    this.list.reload((documents) => {
      const added = documents.find((d) => d.id === documentId);
      if (added) {
        this.select(added);
      }
    });
  }

  /** A document with a new version may be far down the list, so only it is read again and the loaded pages stay. */
  private refresh(documentId: string): void {
    this.api.get(documentId).subscribe({
      next: (document) => {
        this.list.replace(document);
        this.select(document);
      },
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }
}
