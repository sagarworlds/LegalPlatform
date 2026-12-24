import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { CasesApi } from '../../core/api/cases.api';
import { DocumentsApi } from '../../core/api/documents.api';
import { WorkflowsApi } from '../../core/api/workflows.api';
import { AuthService } from '../../core/auth.service';
import { aCase, aDocument, aTemplate, aUser, aWorkflowDetail, aWorkflowSummary } from '../../testing/fixtures';
import { all, click, settle, setValue, text } from '../../testing/helpers';
import { WorkflowsComponent } from './workflows.component';

describe('WorkflowsComponent', () => {
  let fixture: ComponentFixture<WorkflowsComponent>;
  let workflows: jasmine.SpyObj<WorkflowsApi>;
  let cases: jasmine.SpyObj<CasesApi>;
  let documents: jasmine.SpyObj<DocumentsApi>;

  async function create(options: { instances?: ReturnType<typeof aWorkflowSummary>[]; roles?: string[] } = {}) {
    workflows = jasmine.createSpyObj<WorkflowsApi>('WorkflowsApi', ['instances', 'instance', 'templates', 'start', 'approve', 'reject']);
    cases = jasmine.createSpyObj<CasesApi>('CasesApi', ['list']);
    documents = jasmine.createSpyObj<DocumentsApi>('DocumentsApi', ['list']);
    workflows.instances.and.returnValue(of(options.instances ?? [aWorkflowSummary()]));
    workflows.templates.and.returnValue(of([aTemplate(), aTemplate({ id: 'old', name: 'Retired', isActive: false })]));
    cases.list.and.returnValue(of([aCase()]));
    documents.list.and.returnValue(of([aDocument()]));
    const user = aUser({ roles: options.roles ?? ['Attorney'] });
    TestBed.configureTestingModule({
      imports: [WorkflowsComponent],
      providers: [
        provideRouter([]),
        { provide: WorkflowsApi, useValue: workflows },
        { provide: CasesApi, useValue: cases },
        { provide: DocumentsApi, useValue: documents },
        { provide: AuthService, useValue: { user: signal(user), hasAnyRole: (roles: string[]) => roles.some((r) => user.roles.includes(r)) } },
      ],
    });
    fixture = TestBed.createComponent(WorkflowsComponent);
    await settle(fixture);
  }

  const tab = (label: string) => all(fixture, '[role=tab]').find((t) => t.textContent?.trim() === label) as HTMLButtonElement;
  const button = (label: string) => all(fixture, 'button').find((b) => b.textContent?.trim() === label) as HTMLButtonElement | undefined;

  it('shows a compliance officer the workflows without a way to start one', async () => {
    await create({ roles: ['ComplianceOfficer'] });

    expect(all(fixture, '[data-testid=workflow-row]').length).toBeGreaterThan(0);
    expect(fixture.nativeElement.querySelector('#start-workflow')).toBeNull();
    expect(workflows.templates).not.toHaveBeenCalled();
  });

  describe('the list', () => {
    it('starts on "My tasks" and asks the server only for workflows waiting on the user', async () => {
      await create();

      expect(workflows.instances).toHaveBeenCalledOnceWith({ mine: true });
      expect(tab('My tasks').getAttribute('aria-selected')).toBe('true');
    });

    it('shows each workflow with the step it waits on and whether it is the user\'s decision', async () => {
      await create();

      const row = text(fixture, '[data-testid=workflow-row]');
      expect(row).toContain('Contract review');
      expect(row).toContain('Attorney review');
      expect(row).toContain('your decision');
    });

    it('tells the user when nothing is waiting for them', async () => {
      await create({ instances: [] });

      expect(text(fixture, '[data-testid=empty]')).toBe('Nothing is waiting for you.');
    });

    it('switches filter and reloads: all, then a status', async () => {
      await create();

      tab('All').click();
      expect(workflows.instances.calls.mostRecent().args[0]).toEqual({});

      tab('Approved').click();
      expect(workflows.instances.calls.mostRecent().args[0]).toEqual({ status: 'Approved' });
    });

    it('shows why loading failed', async () => {
      await create();
      workflows.instances.and.returnValue(throwError(() => new HttpErrorResponse({ status: 503 })));

      tab('All').click();
      fixture.detectChanges();

      expect(text(fixture, '[role=alert]')).toContain('temporarily unavailable');
    });
  });

  describe('opening a workflow', () => {
    it('shows its steps and history', async () => {
      await create();
      workflows.instance.and.returnValue(
        of(aWorkflowDetail({ history: [{ historyId: 'h1', stepId: 's1', action: 'Started', userId: 'u1', comments: 'please review', actionDate: '2026-01-04T00:00:00Z' }] })),
      );

      click(fixture, '[data-testid=workflow-row]');

      expect(text(fixture, '[data-testid=steps]')).toContain('Attorney review');
      expect(text(fixture, '[data-testid=steps]')).toContain('Final sign-off');
      expect(text(fixture, '[data-testid=history]')).toContain('please review');
    });

    it('offers approve and reject only when the user holds the step\'s role', async () => {
      await create({ instances: [aWorkflowSummary({ canAction: false })] });
      workflows.instance.and.returnValue(of(aWorkflowDetail()));

      click(fixture, '[data-testid=workflow-row]');

      expect(button('Approve')).toBeUndefined();
      expect(button('Reject')).toBeUndefined();
    });
  });

  describe('deciding', () => {
    async function openActionable() {
      await create();
      workflows.instance.and.returnValue(of(aWorkflowDetail()));
      click(fixture, '[data-testid=workflow-row]');
    }

    it('approves with the comment and shows the updated workflow', async () => {
      await openActionable();
      workflows.approve.and.returnValue(of(aWorkflowDetail({ currentStepOrder: 2 })));
      workflows.instances.and.returnValue(of([aWorkflowSummary({ currentStepOrder: 2, currentStepName: 'Final sign-off', currentStepRole: 'SystemAdmin', canAction: false })]));
      await setValue(fixture, '#wf-comments', ' Looks fine ');

      button('Approve')!.click();
      await settle(fixture);

      expect(workflows.approve).toHaveBeenCalledOnceWith('wf-1', 'Looks fine');
      // The next step belongs to another role, so the buttons go away rather than letting a second click fail with 403.
      expect(button('Approve')).toBeUndefined();
    });

    it('rejects with the comment', async () => {
      await openActionable();
      workflows.reject.and.returnValue(of(aWorkflowDetail({ status: 'Rejected' })));
      workflows.instances.and.returnValue(of([aWorkflowSummary({ status: 'Rejected', canAction: false })]));
      await setValue(fixture, '#wf-comments', 'Wrong clause');

      button('Reject')!.click();
      await settle(fixture);

      expect(workflows.reject).toHaveBeenCalledOnceWith('wf-1', 'Wrong clause');
      expect(text(fixture, '#wf-detail + .badge')).toBe('Rejected');
    });

    it('explains a refusal from the server, such as a step assigned to another role', async () => {
      await openActionable();
      workflows.approve.and.returnValue(
        throwError(() => new HttpErrorResponse({ status: 403, error: { title: 'Not assigned to this step', detail: "Step 'Attorney review' needs the 'Attorney' role." } })),
      );

      button('Approve')!.click();
      await settle(fixture);

      expect(text(fixture, '[role=alert]')).toContain("needs the 'Attorney' role");
    });

    it('reloads the workflow when someone else decided first, and says so', async () => {
      await openActionable();
      workflows.approve.and.returnValue(
        throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'Someone else acted on this workflow first.' } })),
      );
      workflows.instance.and.returnValue(of(aWorkflowDetail({ status: 'Rejected' })));
      workflows.instances.and.returnValue(of([]));

      button('Approve')!.click();
      await settle(fixture);

      expect(text(fixture, '[role=alert]')).toContain('Someone else acted on this workflow first.');
      expect(text(fixture, '#wf-detail + .badge')).toBe('Rejected');
      expect(button('Approve')).toBeUndefined();
      expect(button('Reject')).toBeUndefined();
    });
  });

  describe('starting a workflow', () => {
    const submit = () => (fixture.nativeElement.querySelector('#wf-template') as HTMLElement).closest('form')!.dispatchEvent(new Event('submit'));

    it('offers only active templates and the user\'s cases', async () => {
      await create();

      const templateOptions = all(fixture, '#wf-template option').map((o) => o.textContent?.trim());
      expect(templateOptions).toEqual(['Choose a template', 'Contract review (2 steps)']);
      expect(all(fixture, '#wf-entity option').map((o) => o.textContent?.trim())).toEqual(['Choose...', 'CASE-1: Acme v. Roadrunner']);
    });

    it('lists documents instead when the workflow is about a document', async () => {
      await create();

      await setValue(fixture, '#wf-entity-type', 'Document');

      expect(documents.list).toHaveBeenCalled();
      expect(all(fixture, '#wf-entity option').map((o) => o.textContent?.trim())).toEqual(['Choose...', 'NDA']);
    });

    it('needs a template and an item', async () => {
      await create();

      submit();
      fixture.detectChanges();

      expect(workflows.start).not.toHaveBeenCalled();
      expect(text(fixture, '[role=alert]')).toContain('Choose a template');
    });

    it('starts the workflow and shows it', async () => {
      await create();
      workflows.start.and.returnValue(of(aWorkflowDetail({ id: 'wf-new' })));
      await setValue(fixture, '#wf-template', 'tpl-1');
      await setValue(fixture, '#wf-entity', 'case-1');

      submit();
      await settle(fixture);

      expect(workflows.start).toHaveBeenCalledOnceWith({ templateId: 'tpl-1', entityType: 'Case', entityId: 'case-1' });
      expect(text(fixture, '#wf-detail')).toContain('Contract review');
    });
  });

  describe('template management link', () => {
    it('is shown to administrators', async () => {
      await create({ roles: ['SystemAdmin'] });

      expect(text(fixture)).toContain('Manage templates');
    });

    it('is hidden from everyone else', async () => {
      await create({ roles: ['Attorney'] });

      expect(text(fixture)).not.toContain('Manage templates');
    });
  });
});
