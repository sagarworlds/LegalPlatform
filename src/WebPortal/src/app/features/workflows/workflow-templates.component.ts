import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { WorkflowsApi } from '../../core/api/workflows.api';
import { AuthService } from '../../core/auth.service';
import { describeHttpError } from '../../core/http-error';
import { ReviewerRoles, Roles, StepDefinition, TemplateAdminRoles, WorkflowTemplate } from '../../core/models';
import { ErrorBannerComponent } from '../../shared/error-banner.component';

@Component({
  selector: 'app-workflow-templates',
  standalone: true,
  imports: [FormsModule, RouterLink, ErrorBannerComponent],
  templateUrl: './workflow-templates.component.html',
})
export class WorkflowTemplatesComponent implements OnInit {
  private readonly api = inject(WorkflowsApi);
  private readonly auth = inject(AuthService);

  /** Only a role that can open workflows can be given a step. */
  protected readonly roles = ReviewerRoles;
  protected readonly canEdit = computed(() => this.auth.hasAnyRole(TemplateAdminRoles));
  protected readonly templates = signal<WorkflowTemplate[]>([]);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly error = signal('');

  protected name = '';
  protected description = '';
  protected steps: StepDefinition[] = [this.newStep()];

  ngOnInit(): void {
    this.load();
  }

  protected addStep(): void {
    this.steps = [...this.steps, this.newStep()];
  }

  protected removeStep(index: number): void {
    this.steps = this.steps.filter((_, i) => i !== index);
  }

  protected create(): void {
    if (!this.name.trim()) {
      this.error.set('A template name is required.');
      return;
    }
    if (this.steps.length === 0 || this.steps.some((step) => !step.stepName.trim())) {
      this.error.set('Add at least one step, and give every step a name.');
      return;
    }

    this.saving.set(true);
    this.error.set('');

    this.api
      .createTemplate({
        name: this.name.trim(),
        description: this.description.trim(),
        steps: this.steps.map((step) => ({ ...step, stepName: step.stepName.trim(), dueInDays: Math.max(0, Math.trunc(Number(step.dueInDays) || 0)) })),
      })
      .subscribe({
        next: () => {
          this.name = this.description = '';
          this.steps = [this.newStep()];
          this.saving.set(false);
          this.load();
        },
        error: (error: unknown) => {
          this.error.set(describeHttpError(error));
          this.saving.set(false);
        },
      });
  }

  private load(): void {
    this.api.templates().subscribe({
      next: (templates) => {
        this.templates.set(templates);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.loading.set(false);
      },
    });
  }

  private newStep(): StepDefinition {
    return { stepName: '', assignedRole: Roles.Attorney, dueInDays: 3, isRequired: true };
  }
}
