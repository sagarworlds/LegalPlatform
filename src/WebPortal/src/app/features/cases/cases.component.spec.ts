import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { CasesApi } from '../../core/api/cases.api';
import { AuthService } from '../../core/auth.service';
import { aCase, aCaseDetail, aUser, authFor, GUID_A, GUID_B } from '../../testing/fixtures';
import { all, click, settle, setValue, text } from '../../testing/helpers';
import { CasesComponent } from './cases.component';

describe('CasesComponent', () => {
  let fixture: ComponentFixture<CasesComponent>;
  let api: jasmine.SpyObj<CasesApi>;

  async function create(cases = [aCase()], role = 'Attorney') {
    api = jasmine.createSpyObj<CasesApi>('CasesApi', ['list', 'get', 'create', 'addNote']);
    api.list.and.returnValue(of(cases));
    TestBed.configureTestingModule({
      imports: [CasesComponent],
      providers: [
        { provide: CasesApi, useValue: api },
        { provide: AuthService, useValue: authFor(aUser({ roles: [role] })) },
      ],
    });
    fixture = TestBed.createComponent(CasesComponent);
    await settle(fixture);
  }

  const submitNewCase = () => (fixture.nativeElement.querySelector('#new-case + form') as HTMLFormElement).dispatchEvent(new Event('submit'));

  async function fillNewCase(overrides: { title?: string; number?: string; client?: string } = {}) {
    await setValue(fixture, '#case-title', overrides.title ?? 'New matter');
    await setValue(fixture, '#case-number', overrides.number ?? 'CASE-9');
    await setValue(fixture, '#case-client', overrides.client ?? GUID_B);
  }

  it('lists the cases', async () => {
    await create([aCase(), aCase({ id: 'case-2', title: 'Second' })]);

    expect(all(fixture, '[data-testid=case-row]').length).toBe(2);
    expect(text(fixture)).toContain('Acme v. Roadrunner');
  });

  for (const role of ['Client', 'ComplianceOfficer']) {
    it(`offers ${role} the cases to read, without a way to create one or add a note`, async () => {
      await create([aCase()], role);
      api.get.and.returnValue(of(aCaseDetail()));

      click(fixture, '[data-testid=case-row]');
      await settle(fixture);

      expect(text(fixture, '[data-testid=timeline]')).toContain('Case opened');
      expect(fixture.nativeElement.querySelector('#new-case')).toBeNull();
      expect(fixture.nativeElement.querySelector('#case-note')).toBeNull();
    });
  }

  it('does not invite someone who cannot create cases to create the first one', async () => {
    await create([], 'Client');

    expect(text(fixture, '[data-testid=empty]')).toContain('No cases to show');
  });

  it('says so when there are no cases yet', async () => {
    await create([]);

    expect(text(fixture, '[data-testid=empty]')).toContain('No cases yet');
  });

  it('shows why loading failed instead of an empty list', async () => {
    api = jasmine.createSpyObj<CasesApi>('CasesApi', ['list']);
    api.list.and.returnValue(throwError(() => new HttpErrorResponse({ status: 403 })));
    TestBed.configureTestingModule({
      imports: [CasesComponent],
      providers: [{ provide: CasesApi, useValue: api }, { provide: AuthService, useValue: authFor() }],
    });
    fixture = TestBed.createComponent(CasesComponent);
    fixture.detectChanges();

    expect(text(fixture, '[role=alert]')).toContain('permission');
  });

  it('opens a case with its timeline', async () => {
    await create();
    api.get.and.returnValue(of(aCaseDetail()));

    click(fixture, '[data-testid=case-row]');

    expect(api.get).toHaveBeenCalledWith('case-1');
    expect(text(fixture, '[data-testid=timeline]')).toContain('Case opened');
  });

  describe('creating a case', () => {
    it('sends the trimmed values, defaults the lawyer to the signed-in user, then selects and lists the new case', async () => {
      await create();
      api.create.and.returnValue(of(aCaseDetail({ id: 'case-9', title: 'New matter' })));
      await fillNewCase({ title: '  New matter ', number: ' CASE-9 ' });

      submitNewCase();
      await settle(fixture);

      expect(api.create).toHaveBeenCalledOnceWith({
        title: 'New matter',
        description: '',
        caseNumber: 'CASE-9',
        clientId: GUID_B,
        assignedLawyerId: GUID_A,
        deadline: null,
      });
      expect(api.list).toHaveBeenCalledTimes(2);
      expect((fixture.nativeElement.querySelector('#case-title') as HTMLInputElement).value).toBe('');
    });

    it('turns a chosen deadline into an ISO timestamp', async () => {
      await create();
      api.create.and.returnValue(of(aCaseDetail()));
      await fillNewCase();
      await setValue(fixture, '#case-deadline', '2026-03-15');

      submitNewCase();

      expect(api.create.calls.mostRecent().args[0].deadline).toMatch(/^2026-03-1[45]T/);
    });

    it('requires a title and a case number', async () => {
      await create();
      await fillNewCase({ title: ' ', number: '' });

      submitNewCase();
      fixture.detectChanges();

      expect(api.create).not.toHaveBeenCalled();
      expect(text(fixture, '[role=alert]')).toContain('title and a case number');
    });

    it('rejects a client id that is not a GUID before calling the server', async () => {
      await create();
      await fillNewCase({ client: 'client-42' });

      submitNewCase();
      fixture.detectChanges();

      expect(api.create).not.toHaveBeenCalled();
      expect(text(fixture, '[role=alert]')).toContain('client id must be a valid GUID');
    });

    it('keeps what the user typed and shows the server\'s reason when creation fails', async () => {
      await create();
      api.create.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { message: 'Case number CASE-9 is already in use.' } })));
      await fillNewCase();

      submitNewCase();
      fixture.detectChanges();

      expect(text(fixture, '[role=alert]')).toContain('already in use');
      expect((fixture.nativeElement.querySelector('#case-title') as HTMLInputElement).value).toBe('New matter');
    });
  });

  describe('adding a note', () => {
    async function openCase() {
      await create();
      api.get.and.returnValue(of(aCaseDetail()));
      click(fixture, '[data-testid=case-row]');
    }

    const submitNote = () => (fixture.nativeElement.querySelector('#case-note') as HTMLElement).closest('form')!.dispatchEvent(new Event('submit'));

    it('appends the saved entry to the timeline and clears the box', async () => {
      await openCase();
      api.addNote.and.returnValue(of({ id: 't2', eventDescription: 'Called the client', createdBy: GUID_A, createdAt: '2026-01-08T00:00:00Z' }));
      await setValue(fixture, '#case-note', ' Called the client ');

      submitNote();
      await settle(fixture);

      expect(api.addNote).toHaveBeenCalledOnceWith('case-1', 'Called the client');
      expect(all(fixture, '[data-testid=timeline] li').length).toBe(2);
      expect((fixture.nativeElement.querySelector('#case-note') as HTMLInputElement).value).toBe('');
    });

    it('does not send a blank note', async () => {
      await openCase();
      await setValue(fixture, '#case-note', '   ');

      submitNote();

      expect(api.addNote).not.toHaveBeenCalled();
    });
  });
});
