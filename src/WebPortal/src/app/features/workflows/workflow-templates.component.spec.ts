import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { WorkflowsApi } from '../../core/api/workflows.api';
import { AuthService } from '../../core/auth.service';
import { aTemplate, aUser } from '../../testing/fixtures';
import { all, click, settle, setValue, text } from '../../testing/helpers';
import { WorkflowTemplatesComponent } from './workflow-templates.component';

describe('WorkflowTemplatesComponent', () => {
  let fixture: ComponentFixture<WorkflowTemplatesComponent>;
  let api: jasmine.SpyObj<WorkflowsApi>;

  async function create(options: { roles?: string[]; templates?: ReturnType<typeof aTemplate>[] } = {}) {
    api = jasmine.createSpyObj<WorkflowsApi>('WorkflowsApi', ['templates', 'createTemplate']);
    api.templates.and.returnValue(of(options.templates ?? [aTemplate()]));
    const user = aUser({ roles: options.roles ?? ['SystemAdmin'] });
    TestBed.configureTestingModule({
      imports: [WorkflowTemplatesComponent],
      providers: [
        provideRouter([]),
        { provide: WorkflowsApi, useValue: api },
        { provide: AuthService, useValue: { user: signal(user), hasAnyRole: (roles: string[]) => roles.some((r) => user.roles.includes(r)) } },
      ],
    });
    fixture = TestBed.createComponent(WorkflowTemplatesComponent);
    await settle(fixture);
  }

  const submit = () => (fixture.nativeElement.querySelector('#tpl-name') as HTMLElement).closest('form')!.dispatchEvent(new Event('submit'));

  it('lists templates with their steps in order', async () => {
    await create();

    const card = text(fixture, '[data-testid=template]');
    expect(card).toContain('Contract review');
    expect(card).toContain('1. Attorney review');
    expect(card).toContain('2. Final sign-off');
    expect(card).toContain('SystemAdmin');
  });

  it('says so when there are none', async () => {
    await create({ templates: [] });

    expect(text(fixture, '[data-testid=empty]')).toContain('No templates yet');
  });

  it('shows the creation form to administrators', async () => {
    await create({ roles: ['OrganizationAdmin'] });

    expect(fixture.nativeElement.querySelector('#tpl-name')).not.toBeNull();
  });

  it('does not offer the creation form to anyone else, and says why', async () => {
    await create({ roles: ['Attorney'] });

    expect(fixture.nativeElement.querySelector('#tpl-name')).toBeNull();
    expect(text(fixture)).toContain('Only administrators can create templates.');
  });

  describe('creating a template', () => {
    it('sends the trimmed name and steps, with the days to complete as a whole number of at least zero', async () => {
      await create();
      api.createTemplate.and.returnValue(of(aTemplate()));
      await setValue(fixture, '#tpl-name', '  NDA review ');
      await setValue(fixture, '#tpl-description', ' two steps ');
      await setValue(fixture, '#step-name-0', ' Review ');
      await setValue(fixture, '#step-role-0', 'Paralegal');
      await setValue(fixture, '#step-days-0', '2.7');
      click(fixture, 'button.btn-secondary:not([data-testid])');
      await settle(fixture);
      await setValue(fixture, '#step-name-1', 'Sign-off');
      await setValue(fixture, '#step-days-1', '-4');

      submit();
      await settle(fixture);

      expect(api.createTemplate).toHaveBeenCalledOnceWith({
        name: 'NDA review',
        description: 'two steps',
        steps: [
          { stepName: 'Review', assignedRole: 'Paralegal', dueInDays: 2, isRequired: true },
          { stepName: 'Sign-off', assignedRole: 'Attorney', dueInDays: 0, isRequired: true },
        ],
      });
      expect(api.templates).toHaveBeenCalledTimes(2);
    });

    it('needs a name', async () => {
      await create();
      await setValue(fixture, '#step-name-0', 'Review');

      submit();
      fixture.detectChanges();

      expect(api.createTemplate).not.toHaveBeenCalled();
      expect(text(fixture, '[role=alert]')).toContain('template name is required');
    });

    it('needs every step to have a name', async () => {
      await create();
      await setValue(fixture, '#tpl-name', 'NDA');

      submit();
      fixture.detectChanges();

      expect(api.createTemplate).not.toHaveBeenCalled();
      expect(text(fixture, '[role=alert]')).toContain('give every step a name');
    });

    it('adds and removes steps, but never removes the last one', async () => {
      await create();
      expect(all(fixture, '[data-testid=step-editor]').length).toBe(1);
      expect(text(fixture)).not.toContain('Remove step');

      click(fixture, 'fieldset button');
      await settle(fixture);
      expect(all(fixture, '[data-testid=step-editor]').length).toBe(2);

      click(fixture, '[data-testid=step-editor] button');
      await settle(fixture);
      expect(all(fixture, '[data-testid=step-editor]').length).toBe(1);
      expect(text(fixture)).not.toContain('Remove step');
    });

    it('keeps what was typed and explains a refusal', async () => {
      await create();
      api.createTemplate.and.returnValue(throwError(() => new HttpErrorResponse({ status: 403, error: { detail: 'Only administrators may define workflows.' } })));
      await setValue(fixture, '#tpl-name', 'NDA');
      await setValue(fixture, '#step-name-0', 'Review');

      submit();
      await settle(fixture);

      expect(text(fixture, '[role=alert]')).toContain('Only administrators may define workflows.');
      expect((fixture.nativeElement.querySelector('#tpl-name') as HTMLInputElement).value).toBe('NDA');
    });
  });
});
