import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { DocumentsApi } from '../../core/api/documents.api';
import { AuthService } from '../../core/auth.service';
import { FileDownloader } from '../../core/file-downloader';
import { aDocument, aUser, aVersion, authFor } from '../../testing/fixtures';
import { all, chooseFile, click, settle, setValue, text } from '../../testing/helpers';
import { DocumentsComponent, MAX_UPLOAD_BYTES } from './documents.component';

describe('DocumentsComponent', () => {
  let fixture: ComponentFixture<DocumentsComponent>;
  let api: jasmine.SpyObj<DocumentsApi>;
  let downloader: jasmine.SpyObj<FileDownloader>;

  async function create(documents = [aDocument()], role = 'Attorney') {
    api = jasmine.createSpyObj<DocumentsApi>('DocumentsApi', ['list', 'get', 'versions', 'upload', 'uploadVersion', 'download']);
    api.list.and.returnValue(of(documents));
    api.versions.and.returnValue(of([aVersion({ versionNumber: 2, fileName: 'nda-v2.pdf', isCurrent: true }), aVersion({ versionId: 'v0', versionNumber: 1, isCurrent: false })]));
    downloader = jasmine.createSpyObj<FileDownloader>('FileDownloader', ['save']);
    TestBed.configureTestingModule({
      imports: [DocumentsComponent],
      providers: [
        { provide: DocumentsApi, useValue: api },
        { provide: FileDownloader, useValue: downloader },
        { provide: AuthService, useValue: authFor(aUser({ roles: [role] })) },
      ],
    });
    fixture = TestBed.createComponent(DocumentsComponent);
    await settle(fixture);
  }

  const submit = (anchor: string) => (fixture.nativeElement.querySelector(anchor) as HTMLElement).closest('form')!.dispatchEvent(new Event('submit'));
  const pdf = () => new File(['%PDF'], 'contract.pdf', { type: 'application/pdf' });

  it('lists documents with their current version', async () => {
    await create();

    expect(all(fixture, '[data-testid=document-row]').length).toBe(1);
    expect(text(fixture, '[data-testid=document-row]')).toContain('NDA');
    expect(text(fixture, '[data-testid=document-row]')).toContain('v1');
  });

  it('lets a compliance officer read and download documents but not upload any', async () => {
    await create([aDocument()], 'ComplianceOfficer');

    click(fixture, '[data-testid=document-row]');
    await settle(fixture);

    expect(all(fixture, '[data-testid=versions] li').length).toBe(2);
    expect(fixture.nativeElement.querySelector('#upload-doc')).toBeNull();
    expect(fixture.nativeElement.querySelector('#version-file')).toBeNull();
  });

  it('lets a client upload documents and versions', async () => {
    await create([aDocument()], 'Client');

    click(fixture, '[data-testid=document-row]');
    await settle(fixture);

    expect(fixture.nativeElement.querySelector('#upload-doc')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('#version-file')).not.toBeNull();
  });

  it('refuses a file over the size limit without sending it', async () => {
    await create();
    const file = pdf();
    Object.defineProperty(file, 'size', { value: MAX_UPLOAD_BYTES + 1 });
    await setValue(fixture, '#doc-title', 'Scan');
    chooseFile(fixture, '#doc-file', file);

    submit('#doc-file');
    await settle(fixture);

    expect(api.upload).not.toHaveBeenCalled();
    expect(text(fixture)).toContain('Files can be at most 25 MB.');
  });

  it('says so when there are no documents', async () => {
    await create([]);

    expect(text(fixture, '[data-testid=empty]')).toContain('No documents yet');
  });

  it('shows the version history of the selected document, flagging the current one', async () => {
    await create();

    click(fixture, '[data-testid=document-row]');

    expect(api.versions).toHaveBeenCalledWith('doc-1');
    expect(text(fixture, '[data-testid=versions]')).toContain('nda-v2.pdf');
    expect(all(fixture, '[data-testid=versions] li').length).toBe(2);
    expect(text(fixture, '[data-testid=versions]')).toContain('current');
  });

  describe('upload', () => {
    it('needs a title and a file', async () => {
      await create();
      await setValue(fixture, '#doc-title', 'Lease');

      submit('#doc-title');
      fixture.detectChanges();

      expect(api.upload).not.toHaveBeenCalled();
      expect(text(fixture, '[role=alert]')).toContain('A title and a file are required.');
    });

    it('sends the file with its title and category, then selects the new document', async () => {
      await create();
      const uploaded = aDocument({ id: 'doc-9', title: 'Lease' });
      api.upload.and.returnValue(of({ documentId: 'doc-9', versionId: 'v1', message: 'ok' }));
      // The reload after the upload returns the new document too.
      api.list.and.returnValue(of([aDocument(), uploaded]));
      await setValue(fixture, '#doc-title', ' Lease ');
      await setValue(fixture, '#doc-category', 'Evidence');
      const file = pdf();
      chooseFile(fixture, '#doc-file', file);

      submit('#doc-title');
      await settle(fixture);

      expect(api.upload).toHaveBeenCalledOnceWith(file, 'Lease', 'Evidence');
      expect(api.versions).toHaveBeenCalledWith('doc-9');
      expect((fixture.nativeElement.querySelector('#doc-title') as HTMLInputElement).value).toBe('');
      expect((fixture.nativeElement.querySelector('#doc-file') as HTMLInputElement).value).toBe('');
    });

    it('shows the server\'s reason when the upload is refused and keeps the form', async () => {
      await create();
      api.upload.and.returnValue(throwError(() => new HttpErrorResponse({ status: 400, error: { title: 'File type not allowed', detail: 'Executable files cannot be uploaded.' } })));
      await setValue(fixture, '#doc-title', 'Tool');
      chooseFile(fixture, '#doc-file', pdf());

      submit('#doc-title');
      await settle(fixture);

      expect(text(fixture, '[role=alert]')).toContain('Executable files cannot be uploaded.');
      expect((fixture.nativeElement.querySelector('#doc-title') as HTMLInputElement).value).toBe('Tool');
    });
  });

  describe('new version', () => {
    it('uploads the file with the change comment and reads only that document again', async () => {
      await create();
      click(fixture, '[data-testid=document-row]');
      await settle(fixture);
      api.uploadVersion.and.returnValue(of({ documentId: 'doc-1', versionId: 'v3', message: 'ok' }));
      api.get.and.returnValue(of(aDocument({ currentVersion: aVersion({ versionNumber: 3 }) })));
      const file = pdf();
      chooseFile(fixture, '#version-file', file);
      await setValue(fixture, '#version-comment', ' Fixed clause 4 ');

      submit('#version-file');
      await settle(fixture);

      expect(api.uploadVersion).toHaveBeenCalledOnceWith('doc-1', file, 'Fixed clause 4');
      expect(api.get).toHaveBeenCalledOnceWith('doc-1');
      expect(api.list).toHaveBeenCalledTimes(1);
      expect(text(fixture, '[data-testid=document-row]')).toContain('v3');
      expect((fixture.nativeElement.querySelector('#version-comment') as HTMLInputElement).value).toBe('');
    });

    it('needs a file', async () => {
      await create();
      click(fixture, '[data-testid=document-row]');

      submit('#version-file');
      fixture.detectChanges();

      expect(api.uploadVersion).not.toHaveBeenCalled();
      expect(text(fixture, '[role=alert]')).toContain('Choose the file for the new version.');
    });
  });

  describe('download', () => {
    const buttonLabelled = (label: string) =>
      all(fixture, 'button').find((b) => b.textContent?.trim() === label) as HTMLButtonElement;

    it('saves the current version under its file name', async () => {
      await create();
      const blob = new Blob(['%PDF']);
      api.download.and.returnValue(of(blob));
      click(fixture, '[data-testid=document-row]');

      buttonLabelled('Download current').click();

      expect(api.download).toHaveBeenCalledWith('doc-1', undefined);
      expect(downloader.save).toHaveBeenCalledWith(blob, 'nda.pdf');
    });

    it('saves a chosen older version under that version\'s file name', async () => {
      await create();
      const blob = new Blob(['old']);
      api.download.and.returnValue(of(blob));
      click(fixture, '[data-testid=document-row]');

      // The second "Download" button belongs to the older version (the list is newest first).
      all(fixture, '[data-testid=versions] li button')[1].click();

      expect(api.download).toHaveBeenCalledWith('doc-1', 'v0');
      expect(downloader.save).toHaveBeenCalledWith(blob, 'nda.pdf');
    });

    it('reports a failed download instead of saving an empty file', async () => {
      await create();
      api.download.and.returnValue(throwError(() => new HttpErrorResponse({ status: 404, error: { title: 'Document not found' } })));
      click(fixture, '[data-testid=document-row]');

      buttonLabelled('Download current').click();
      fixture.detectChanges();

      expect(downloader.save).not.toHaveBeenCalled();
      expect(text(fixture, '[role=alert]')).toContain('Document not found');
    });
  });
});
