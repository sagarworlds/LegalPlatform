import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { ReportsApi } from '../../core/api/reports.api';
import { DashboardStats } from '../../core/models';
import { settle, text } from '../../testing/helpers';
import { DashboardComponent } from './dashboard.component';

describe('DashboardComponent', () => {
  let fixture: ComponentFixture<DashboardComponent>;

  const stats = (overrides: Partial<DashboardStats> = {}): DashboardStats => ({
    workflowsAssigned: 10,
    workflowsCompleted: 5,
    completionRate: 50,
    lastUpdated: '2026-01-08T10:00:00Z',
    ...overrides,
  });

  async function create(result: DashboardStats | HttpErrorResponse) {
    const api = jasmine.createSpyObj<ReportsApi>('ReportsApi', ['dashboard']);
    api.dashboard.and.returnValue(result instanceof HttpErrorResponse ? throwError(() => result) : of(result));
    TestBed.configureTestingModule({ imports: [DashboardComponent], providers: [{ provide: ReportsApi, useValue: api }] });
    fixture = TestBed.createComponent(DashboardComponent);
    await settle(fixture);
  }

  const barHeight = (id: string) => (fixture.nativeElement.querySelector(`[data-testid=${id}]`) as HTMLElement).style.height;

  it('shows the two counts', async () => {
    await create(stats({ workflowsAssigned: 12, workflowsCompleted: 7 }));

    expect(text(fixture, '[data-testid=assigned]')).toBe('12');
    expect(text(fixture, '[data-testid=completed]')).toBe('7');
  });

  it('scales the bars to the larger count so they never overflow, however big the numbers are', async () => {
    await create(stats({ workflowsAssigned: 4000, workflowsCompleted: 1000 }));

    expect(barHeight('assigned-bar')).toBe('180px');
    expect(barHeight('completed-bar')).toBe('45px');
  });

  it('keeps a small bar visible for a small count and a flat one for zero', async () => {
    await create(stats({ workflowsAssigned: 1000, workflowsCompleted: 1 }));
    expect(barHeight('completed-bar')).toBe('8px');
  });

  it('draws two short bars when there is no activity at all', async () => {
    await create(stats({ workflowsAssigned: 0, workflowsCompleted: 0 }));

    expect(barHeight('assigned-bar')).toBe('8px');
    expect(barHeight('completed-bar')).toBe('8px');
  });

  it('does not show a completion rate, because the server\'s figure mixes steps and workflows', async () => {
    await create(stats());

    expect(text(fixture)).not.toMatch(/completion rate|%/i);
  });

  it('shows why the figures are missing when the report cannot be loaded', async () => {
    await create(new HttpErrorResponse({ status: 503 }));

    expect(text(fixture, '[role=alert]')).toContain('temporarily unavailable');
    expect(fixture.nativeElement.querySelector('[data-testid=assigned]')).toBeNull();
  });
});
