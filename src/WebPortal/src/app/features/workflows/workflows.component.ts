import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CasesApi } from '../../core/api/cases.api';
import { DocumentsApi } from '../../core/api/documents.api';
import { InstanceListOptions, WorkflowsApi } from '../../core/api/workflows.api';
import { AuthService } from '../../core/auth.service';
import { describeHttpError } from '../../core/http-error';
import { StaffRoles, TemplateAdminRoles, WorkflowInstanceDetail, WorkflowInstanceSummary, WorkflowTemplate } from '../../core/models';
import { fetchAll } from '../../core/paging';
import { ErrorBannerComponent } from '../../shared/error-banner.component';
import { ShortIdPipe } from '../../shared/short-id.pipe';

export type WorkflowFilter = 'mine' | 'all' | 'Pending' | 'Approved' | 'Rejected';

export const WORKFLOW_FILTERS: readonly { value: WorkflowFilter; label: string }[] = [
  { value: 'mine', label: 'My tasks' },
  { value: 'all', label: 'All' },
  { value: 'Pending', label: 'Pending' },
  { value: 'Approved', label: 'Approved' },
  { value: 'Rejected', label: 'Rejected' },
];

export const ENTITY_TYPES = ['Case', 'Document'] as const;

interface EntityOption {
  id: string;
  label: string;
}

@Component({
  selector: 'app-workflows',
  standalone: true,
  imports: [FormsModule, DatePipe, RouterLink, ErrorBannerComponent, ShortIdPipe],
  templateUrl: './workflows.component.html',
})
export class WorkflowsComponent implements OnInit {
  private readonly workflows = inject(WorkflowsApi);
  private readonly cases = inject(CasesApi);
  private readonly documents = inject(DocumentsApi);
  private readonly auth = inject(AuthService);

  protected readonly filters = WORKFLOW_FILTERS;
  protected readonly entityTypes = ENTITY_TYPES;
  protected readonly canManageTemplates = computed(() => this.auth.hasAnyRole(TemplateAdminRoles));
  protected readonly canStart = computed(() => this.auth.hasAnyRole(StaffRoles));

  protected readonly filter = signal<WorkflowFilter>('mine');
  protected readonly instances = signal<WorkflowInstanceSummary[]>([]);
  protected readonly selected = signal<WorkflowInstanceDetail | null>(null);
  /** Whether the signed-in user may decide the selected workflow's current step (the detail response does not say). */
  protected readonly canDecide = signal(false);
  protected readonly templates = signal<WorkflowTemplate[]>([]);
  protected readonly entityOptions = signal<EntityOption[]>([]);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly error = signal('');

  protected comments = '';
  protected templateId = '';
  protected entityType: string = ENTITY_TYPES[0];
  protected entityId = '';

  ngOnInit(): void {
    this.loadInstances();
    if (this.canStart()) {
      this.loadTemplates();
      this.loadEntityOptions();
    }
  }

  protected setFilter(filter: WorkflowFilter): void {
    this.filter.set(filter);
    this.selected.set(null);
    this.loadInstances();
  }

  protected open(summary: WorkflowInstanceSummary): void {
    this.error.set('');
    this.comments = '';

    this.workflows.instance(summary.id).subscribe({
      next: (detail) => {
        this.selected.set(detail);
        this.canDecide.set(summary.canAction);
      },
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }

  protected decide(action: 'approve' | 'reject'): void {
    const current = this.selected();
    if (!current) {
      return;
    }

    this.saving.set(true);
    this.error.set('');

    const call = action === 'approve' ? this.workflows.approve(current.id, this.comments.trim()) : this.workflows.reject(current.id, this.comments.trim());
    call.subscribe({
      next: (detail) => {
        this.selected.set(detail);
        this.canDecide.set(false);
        this.comments = '';
        this.saving.set(false);
        this.loadInstances(detail.id);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.saving.set(false);

        // Someone else decided first. Show where the workflow stands before another decision can be made: its next
        // step may be one this user is allowed to act on but has not seen yet.
        if (error instanceof HttpErrorResponse && error.status === 409) {
          this.reload(current.id);
        }
      },
    });
  }

  /** Replaces the shown workflow with the server's current state; deciding stays off until that has arrived. */
  private reload(id: string): void {
    this.canDecide.set(false);
    this.workflows.instance(id).subscribe({
      next: (detail) => {
        this.selected.set(detail);
        this.loadInstances(detail.id);
      },
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }

  protected onEntityTypeChanged(): void {
    this.entityId = '';
    this.loadEntityOptions();
  }

  protected start(): void {
    if (!this.templateId || !this.entityId) {
      this.error.set('Choose a template and the case or document the workflow is about.');
      return;
    }

    this.saving.set(true);
    this.error.set('');

    this.workflows.start({ templateId: this.templateId, entityType: this.entityType, entityId: this.entityId }).subscribe({
      next: (detail) => {
        this.templateId = this.entityId = '';
        this.selected.set(detail);
        this.canDecide.set(false);
        this.saving.set(false);
        this.loadInstances(detail.id);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.saving.set(false);
      },
    });
  }

  /** Reloads the list for the current filter; with an id, refreshes whether the user may decide that workflow. */
  private loadInstances(refreshDecisionFor?: string): void {
    this.workflows.instances(this.toOptions(this.filter())).subscribe({
      next: (instances) => {
        this.instances.set(instances);
        this.loading.set(false);

        const refreshed = refreshDecisionFor ? instances.find((i) => i.id === refreshDecisionFor) : undefined;
        if (refreshed) {
          this.canDecide.set(refreshed.canAction);
        }
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.loading.set(false);
      },
    });
  }

  private loadTemplates(): void {
    this.workflows.templates().subscribe({
      next: (templates) => this.templates.set(templates.filter((t) => t.isActive)),
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }

  private loadEntityOptions(): void {
    if (this.entityType === 'Document') {
      fetchAll((from, size) => this.documents.list(from, size)).subscribe({
        next: (documents) => this.entityOptions.set(documents.map((d) => ({ id: d.id, label: d.title }))),
        error: (error: unknown) => this.error.set(describeHttpError(error)),
      });
    } else {
      fetchAll((from, size) => this.cases.list(from, size)).subscribe({
        next: (cases) => this.entityOptions.set(cases.map((c) => ({ id: c.id, label: `${c.caseNumber}: ${c.title}` }))),
        error: (error: unknown) => this.error.set(describeHttpError(error)),
      });
    }
  }

  private toOptions(filter: WorkflowFilter): InstanceListOptions {
    switch (filter) {
      case 'mine':
        return { mine: true };
      case 'all':
        return {};
      default:
        return { status: filter };
    }
  }
}
