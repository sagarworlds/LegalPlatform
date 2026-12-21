import { DatePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { ReportsApi } from '../../core/api/reports.api';
import { describeHttpError } from '../../core/http-error';
import { DashboardStats } from '../../core/models';
import { ErrorBannerComponent } from '../../shared/error-banner.component';

const MAX_BAR_HEIGHT_PX = 180;
const MIN_BAR_HEIGHT_PX = 8;

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [DatePipe, ErrorBannerComponent],
  templateUrl: './dashboard.component.html',
})
export class DashboardComponent implements OnInit {
  private readonly reports = inject(ReportsApi);

  protected readonly stats = signal<DashboardStats | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');

  /** The tallest bar represents the larger of the two counts, so the chart stays inside its box however big the numbers get. */
  protected readonly assignedBarHeight = computed(() => this.barHeight(this.stats()?.workflowsAssigned ?? 0));
  protected readonly completedBarHeight = computed(() => this.barHeight(this.stats()?.workflowsCompleted ?? 0));

  ngOnInit(): void {
    this.reports.dashboard().subscribe({
      next: (stats) => {
        this.stats.set(stats);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.loading.set(false);
      },
    });
  }

  private barHeight(value: number): number {
    const stats = this.stats();
    const largest = Math.max(stats?.workflowsAssigned ?? 0, stats?.workflowsCompleted ?? 0);
    return largest === 0 ? MIN_BAR_HEIGHT_PX : Math.max(MIN_BAR_HEIGHT_PX, Math.round((value / largest) * MAX_BAR_HEIGHT_PX));
  }
}
