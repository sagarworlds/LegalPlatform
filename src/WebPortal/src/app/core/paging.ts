import { signal } from '@angular/core';
import { EMPTY, expand, Observable, reduce } from 'rxjs';

/** How many items a list page shows at first, and how many "Load more" adds. */
export const PAGE_SIZE = 20;

/** The most the services return for one request. */
export const MAX_PAGE_SIZE = 100;

export type FetchPage<T> = (from: number, size: number) => Observable<T[]>;

/** Every item, fetched a page at a time. For pickers, where the one wanted may be far down the list. */
export function fetchAll<T>(fetch: FetchPage<T>): Observable<T[]> {
  let from = 0;
  return fetch(from, MAX_PAGE_SIZE).pipe(
    expand((page) => (page.length < MAX_PAGE_SIZE ? EMPTY : fetch((from += MAX_PAGE_SIZE), MAX_PAGE_SIZE))),
    reduce((all, page) => all.concat(page), [] as T[]),
  );
}

/** A list shown a page at a time, growing as "Load more" is used. */
export class PagedList<T extends { id: string }> {
  readonly items = signal<T[]>([]);
  readonly hasMore = signal(false);
  /** True until the first page has arrived, or failed to. */
  readonly loading = signal(true);
  /** True while any page is on its way, so it is not asked for twice. */
  readonly busy = signal(false);

  /** Counts restarts of the list, so that a page asked for before the latest one is ignored when it arrives. */
  private generation = 0;

  constructor(
    private readonly fetch: FetchPage<T>,
    private readonly failed: (error: unknown) => void,
  ) {}

  /** Shows the first page again, for example after something was added. */
  reload(loaded?: (items: T[]) => void): void {
    this.generation++;
    this.load(0, loaded);
  }

  loadMore(): void {
    this.load(this.items().length);
  }

  /** Replaces one shown item with the server's newer state of it. */
  replace(item: T): void {
    this.items.update((all) => all.map((shown) => (shown.id === item.id ? item : shown)));
  }

  private load(from: number, loaded?: (items: T[]) => void): void {
    const generation = this.generation;
    this.busy.set(true);

    this.fetch(from, PAGE_SIZE).subscribe({
      next: (page) => {
        if (generation !== this.generation) {
          return;
        }

        // Something added meanwhile pushes older items down a place; those must not be listed twice.
        this.items.update((shown) => (from === 0 ? page : [...shown, ...page.filter((item) => !shown.some((s) => s.id === item.id))]));
        this.hasMore.set(page.length === PAGE_SIZE);
        this.loading.set(false);
        this.busy.set(false);
        loaded?.(this.items());
      },
      error: (error: unknown) => {
        if (generation !== this.generation) {
          return;
        }

        this.loading.set(false);
        this.busy.set(false);
        this.failed(error);
      },
    });
  }
}
