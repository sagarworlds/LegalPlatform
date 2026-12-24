import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { GATEWAY_URL } from './api-config';
import { AuditApi } from './audit.api';
import { CasesApi } from './cases.api';
import { DocumentsApi } from './documents.api';
import { NotificationsApi } from './notifications.api';
import { ReportsApi } from './reports.api';
import { SearchApi } from './search.api';
import { WorkflowsApi } from './workflows.api';

const GW = 'http://gateway.test';

describe('API services', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: GATEWAY_URL, useValue: GW }],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  describe('CasesApi', () => {
    it('lists, reads, creates and adds notes through /api/v1/cases', () => {
      const api = TestBed.inject(CasesApi);

      api.list().subscribe();
      expect(http.expectOne(`${GW}/api/v1/cases`).request.method).toBe('GET');

      api.list(40, 20).subscribe();
      expect(http.expectOne(`${GW}/api/v1/cases?from=40&size=20`).request.method).toBe('GET');

      api.get('c1').subscribe();
      expect(http.expectOne(`${GW}/api/v1/cases/c1`).request.method).toBe('GET');

      const created = { caseNumber: 'C-1', title: 'T', description: 'D', clientId: 'a', assignedLawyerId: 'b', priority: 'High' };
      api.create(created as never).subscribe();
      const create = http.expectOne(`${GW}/api/v1/cases`);
      expect(create.request.method).toBe('POST');
      expect(create.request.body).toEqual(created);

      api.addNote('c1', 'Called the client').subscribe();
      const note = http.expectOne(`${GW}/api/v1/cases/c1/notes`);
      expect(note.request.method).toBe('POST');
      expect(note.request.body).toEqual({ eventDescription: 'Called the client' });
    });
  });

  describe('DocumentsApi', () => {
    it('lists with paging only when given', () => {
      const api = TestBed.inject(DocumentsApi);

      api.list().subscribe();
      expect(http.expectOne(`${GW}/api/v1/documents`).request.params.keys()).toEqual([]);

      api.list(20, 10).subscribe();
      const paged = http.expectOne((r) => r.url === `${GW}/api/v1/documents`);
      expect(paged.request.params.get('from')).toBe('20');
      expect(paged.request.params.get('size')).toBe('10');
    });

    it('uploads the file with its title and category in the multipart body', () => {
      const file = new File(['pdf'], 'nda.pdf', { type: 'application/pdf' });

      TestBed.inject(DocumentsApi).upload(file, 'NDA', 'Contract').subscribe();

      const request = http.expectOne(`${GW}/api/v1/documents`);
      const form = request.request.body as FormData;
      expect(request.request.method).toBe('POST');
      expect((form.get('file') as File).name).toBe('nda.pdf');
      expect(form.get('title')).toBe('NDA');
      expect(form.get('category')).toBe('Contract');
    });

    it('uploads a new version with its change comment', () => {
      const file = new File(['pdf'], 'nda-v2.pdf');

      TestBed.inject(DocumentsApi).uploadVersion('d1', file, 'Fixed clause 4').subscribe();

      const request = http.expectOne(`${GW}/api/v1/documents/d1/versions`);
      expect(request.request.method).toBe('POST');
      expect((request.request.body as FormData).get('changeComment')).toBe('Fixed clause 4');
    });

    it('lists versions and downloads the current or a specific version as a blob', () => {
      const api = TestBed.inject(DocumentsApi);

      api.versions('d1').subscribe();
      http.expectOne(`${GW}/api/v1/documents/d1/versions`);

      api.download('d1').subscribe();
      expect(http.expectOne(`${GW}/api/v1/documents/d1/download`).request.responseType).toBe('blob');

      api.download('d1', 'v2').subscribe();
      expect(http.expectOne(`${GW}/api/v1/documents/d1/versions/v2/download`).request.responseType).toBe('blob');
    });

    it('reports a refused download with the server\'s explanation rather than a blob', async () => {
      const result = firstValueFrom(TestBed.inject(DocumentsApi).download('d1')).catch((e) => e);
      http
        .expectOne(`${GW}/api/v1/documents/d1/download`)
        .flush(new Blob([JSON.stringify({ title: 'Document not found' })]), { status: 404, statusText: 'Not Found' });

      const error = await result;

      expect(error.status).toBe(404);
      expect(error.error).toEqual({ title: 'Document not found' });
    });
  });

  describe('WorkflowsApi', () => {
    it('reads and creates templates', () => {
      const api = TestBed.inject(WorkflowsApi);

      api.templates().subscribe();
      expect(http.expectOne(`${GW}/api/v1/workflows/templates`).request.method).toBe('GET');

      const template = { name: 'N', description: 'D', steps: [] };
      api.createTemplate(template).subscribe();
      const create = http.expectOne(`${GW}/api/v1/workflows/templates`);
      expect(create.request.method).toBe('POST');
      expect(create.request.body).toEqual(template);
    });

    it('filters instances by status and by "mine", leaving unset filters out', () => {
      const api = TestBed.inject(WorkflowsApi);

      api.instances().subscribe();
      expect(http.expectOne(`${GW}/api/v1/workflows/instances`).request.params.keys()).toEqual([]);

      api.instances({ status: 'Pending', mine: true, size: 50 }).subscribe();
      const filtered = http.expectOne((r) => r.url === `${GW}/api/v1/workflows/instances`);
      expect(filtered.request.params.get('status')).toBe('Pending');
      expect(filtered.request.params.get('mine')).toBe('true');
      expect(filtered.request.params.get('size')).toBe('50');
      expect(filtered.request.params.has('from')).toBeFalse();
    });

    it('starts, reads, approves and rejects an instance', () => {
      const api = TestBed.inject(WorkflowsApi);
      const start = { templateId: 't', entityType: 'Case', entityId: 'e' };

      api.start(start).subscribe();
      const started = http.expectOne(`${GW}/api/v1/workflows/instances`);
      expect(started.request.method).toBe('POST');
      expect(started.request.body).toEqual(start);

      api.instance('i1').subscribe();
      http.expectOne(`${GW}/api/v1/workflows/instances/i1`);

      api.approve('i1', 'ok').subscribe();
      const approve = http.expectOne(`${GW}/api/v1/workflows/instances/i1/approve`);
      expect(approve.request.body).toEqual({ comments: 'ok' });

      api.reject('i1', 'no').subscribe();
      const reject = http.expectOne(`${GW}/api/v1/workflows/instances/i1/reject`);
      expect(reject.request.body).toEqual({ comments: 'no' });
    });
  });

  describe('SearchApi', () => {
    it('sends the text and only the options that were set', () => {
      const api = TestBed.inject(SearchApi);

      api.search('lease').subscribe();
      const plain = http.expectOne((r) => r.url === `${GW}/api/v1/search`);
      expect(plain.request.params.get('q')).toBe('lease');
      expect(plain.request.params.has('type')).toBeFalse();

      api.search('lease', { type: 'Case', from: 20, size: 20 }).subscribe();
      const paged = http.expectOne((r) => r.url === `${GW}/api/v1/search`);
      expect(paged.request.params.get('type')).toBe('Case');
      expect(paged.request.params.get('from')).toBe('20');
    });

    it('encodes characters that would otherwise change the meaning of the query string', () => {
      // "&" would start a new parameter and a literal "+" would reach ASP.NET as a space ("C++" would search for "C").
      TestBed.inject(SearchApi).search('Smith & Jones C++ 100%').subscribe();

      const request = http.expectOne((r) => r.url === `${GW}/api/v1/search`);
      expect(request.request.urlWithParams).toContain('q=Smith%20%26%20Jones%20C%2B%2B%20100%25');
    });
  });

  describe('AuditApi', () => {
    it('queries with the filters and paging', () => {
      TestBed.inject(AuditApi).query({ action: 'Login', entityType: '' }, 100, 50).subscribe();

      const request = http.expectOne((r) => r.url === `${GW}/api/v1/audit`);
      expect(request.request.params.get('action')).toBe('Login');
      expect(request.request.params.has('entityType')).toBeFalse();
      expect(request.request.params.get('from')).toBe('100');
      expect(request.request.params.get('size')).toBe('50');
    });

    it('exports as CSV through a POST and receives a blob', () => {
      TestBed.inject(AuditApi).exportCsv({ action: 'Login' }).subscribe();

      const request = http.expectOne(`${GW}/api/v1/audit/export`);
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toEqual({ format: 'csv', action: 'Login' });
      expect(request.request.responseType).toBe('blob');
    });

    it('reports a refused export with the server\'s explanation', async () => {
      const result = firstValueFrom(TestBed.inject(AuditApi).exportCsv({})).catch((e) => e);
      http
        .expectOne(`${GW}/api/v1/audit/export`)
        .flush(new Blob([JSON.stringify({ title: 'Too many records to export', detail: 'Narrow the filters.' })]), { status: 400, statusText: 'Bad Request' });

      expect((await result).error.detail).toBe('Narrow the filters.');
    });
  });

  describe('NotificationsApi and ReportsApi', () => {
    it('lists notifications and marks one read', () => {
      const api = TestBed.inject(NotificationsApi);

      api.list().subscribe();
      http.expectOne(`${GW}/api/v1/notifications`);

      api.list(20, 20).subscribe();
      http.expectOne(`${GW}/api/v1/notifications?from=20&size=20`);

      api.unreadCount().subscribe();
      http.expectOne(`${GW}/api/v1/notifications/unread-count`);

      api.markRead('n1').subscribe();
      const request = http.expectOne(`${GW}/api/v1/notifications/n1/read`);
      expect(request.request.method).toBe('POST');
    });

    it('reads the dashboard report', () => {
      TestBed.inject(ReportsApi).dashboard().subscribe();

      http.expectOne(`${GW}/api/v1/reports/dashboard`);
    });
  });
});
