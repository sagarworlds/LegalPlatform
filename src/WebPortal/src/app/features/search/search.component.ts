import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SearchApi } from '../../core/api/search.api';
import { AuthService } from '../../core/auth.service';
import { describeHttpError } from '../../core/http-error';
import { ReviewerRoles, SearchItem } from '../../core/models';
import { ErrorBannerComponent } from '../../shared/error-banner.component';

export const SEARCH_TYPES = [
  { value: '', label: 'All types' },
  { value: 'Case', label: 'Cases' },
  { value: 'Document', label: 'Documents' },
  { value: 'Workflow', label: 'Workflows' },
] as const;

const PAGE_SIZE = 20;

@Component({
  selector: 'app-search',
  standalone: true,
  imports: [FormsModule, DatePipe, ErrorBannerComponent],
  templateUrl: './search.component.html',
})
export class SearchComponent {
  private readonly api = inject(SearchApi);
  private readonly auth = inject(AuthService);

  /** Workflows are never found for a client, so the filter does not offer them. */
  protected readonly types = this.auth.hasAnyRole(ReviewerRoles) ? SEARCH_TYPES : SEARCH_TYPES.filter((t) => t.value !== 'Workflow');
  protected readonly results = signal<SearchItem[]>([]);
  protected readonly searched = signal(false);
  protected readonly hasMore = signal(false);
  protected readonly loading = signal(false);
  protected readonly error = signal('');

  protected text = '';
  protected type = '';

  /** The query the shown results belong to, so "load more" continues that search even if the form was edited since. */
  private lastQuery: { text: string; type: string } | null = null;

  protected run(): void {
    const text = this.text.trim();
    if (!text) {
      this.error.set('Enter something to search for.');
      return;
    }

    this.lastQuery = { text, type: this.type };
    this.results.set([]);
    this.fetch(0);
  }

  protected loadMore(): void {
    if (this.lastQuery) {
      this.fetch(this.results().length);
    }
  }

  private fetch(from: number): void {
    const query = this.lastQuery;
    if (!query) {
      return;
    }

    this.loading.set(true);
    this.error.set('');

    this.api.search(query.text, { type: query.type || undefined, from, size: PAGE_SIZE }).subscribe({
      next: (items) => {
        this.results.update((existing) => [...existing, ...items]);
        this.hasMore.set(items.length === PAGE_SIZE);
        this.searched.set(true);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.error.set(describeHttpError(error));
        this.loading.set(false);
      },
    });
  }
}
