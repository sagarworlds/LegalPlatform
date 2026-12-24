import { DatePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CasesApi } from '../../core/api/cases.api';
import { AuthService } from '../../core/auth.service';
import { describeHttpError } from '../../core/http-error';
import { CaseDetail, CaseSummary, StaffRoles } from '../../core/models';
import { ErrorBannerComponent } from '../../shared/error-banner.component';
import { ShortIdPipe } from '../../shared/short-id.pipe';
import { isGuid } from '../../shared/validators';

@Component({
  selector: 'app-cases',
  standalone: true,
  imports: [FormsModule, DatePipe, ErrorBannerComponent, ShortIdPipe],
  templateUrl: './cases.component.html',
})
export class CasesComponent implements OnInit {
  private readonly api = inject(CasesApi);
  private readonly auth = inject(AuthService);

  protected readonly canChange = computed(() => this.auth.hasAnyRole(StaffRoles));
  protected readonly cases = signal<CaseSummary[]>([]);
  protected readonly selected = signal<CaseDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly error = signal('');

  protected title = '';
  protected caseNumber = '';
  protected description = '';
  protected deadline = '';
  protected clientId = '';
  /** Defaults to the signed-in lawyer; the case can be assigned to a colleague by id. */
  protected assignedLawyerId = this.auth.user()?.id ?? '';
  protected note = '';

  ngOnInit(): void {
    this.load();
  }

  protected select(summary: CaseSummary): void {
    this.error.set('');
    this.api.get(summary.id).subscribe({
      next: (detail) => this.selected.set(detail),
      error: (error: unknown) => this.error.set(describeHttpError(error)),
    });
  }

  protected create(): void {
    const problem = this.validateNewCase();
    if (problem) {
      this.error.set(problem);
      return;
    }

    this.saving.set(true);
    this.error.set('');

    this.api
      .create({
        title: this.title.trim(),
        description: this.description.trim(),
        caseNumber: this.caseNumber.trim(),
        clientId: this.clientId.trim(),
        assignedLawyerId: this.assignedLawyerId.trim(),
        deadline: this.deadline ? new Date(this.deadline).toISOString() : null,
      })
      .subscribe({
        next: (created) => {
          this.title = this.caseNumber = this.description = this.deadline = this.clientId = '';
          this.saving.set(false);
          this.selected.set(created);
          this.load();
        },
        error: (error: unknown) => {
          this.error.set(describeHttpError(error));
          this.saving.set(false);
        },
      });
  }

  protected addNote(): void {
    const current = this.selected();
    const text = this.note.trim();
    if (!current || !text) {
      return;
    }

    this.saving.set(true);
    this.error.set('');

    this.api.addNote(current.id, text).subscribe({
      next: (entry) => {
        this.selected.set({ ...current, timelineEntries: [...current.timelineEntries, entry] });
        this.note = '';
        this.saving.set(false);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.saving.set(false);
      },
    });
  }

  private load(): void {
    this.api.list().subscribe({
      next: (cases) => {
        this.cases.set(cases);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.loading.set(false);
      },
    });
  }

  private validateNewCase(): string | null {
    if (!this.title.trim() || !this.caseNumber.trim()) {
      return 'A title and a case number are required.';
    }
    if (!isGuid(this.clientId)) {
      return 'The client id must be a valid GUID (for example 3fa85f64-5717-4562-b3fc-2c963f66afa6).';
    }
    if (!isGuid(this.assignedLawyerId)) {
      return 'The assigned lawyer id must be a valid GUID.';
    }
    return null;
  }
}
