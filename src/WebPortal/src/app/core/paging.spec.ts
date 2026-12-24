import { of, Subject, throwError } from 'rxjs';
import { fetchAll, MAX_PAGE_SIZE, PagedList, PAGE_SIZE } from './paging';

type Item = { id: string };

const items = (count: number, start = 0): Item[] => Array.from({ length: count }, (_, i) => ({ id: `i${start + i}` }));

describe('paging', () => {
  describe('PagedList', () => {
    let failed: jasmine.Spy;

    beforeEach(() => (failed = jasmine.createSpy('failed')));

    it('shows the first page and offers more only when it came back full', () => {
      const full = new PagedList<Item>(() => of(items(PAGE_SIZE)), failed);
      const short = new PagedList<Item>(() => of(items(3)), failed);

      full.reload();
      short.reload();

      expect(full.loading()).toBeFalse();
      expect(full.hasMore()).toBeTrue();
      expect(short.hasMore()).toBeFalse();
    });

    it('adds the next page after the items shown, without repeating one', () => {
      const fetch = jasmine.createSpy('fetch').and.returnValues(of(items(PAGE_SIZE)), of([{ id: `i${PAGE_SIZE - 1}` }, { id: 'older' }]));
      const list = new PagedList<Item>(fetch, failed);

      list.reload();
      list.loadMore();

      expect(fetch).toHaveBeenCalledWith(PAGE_SIZE, PAGE_SIZE);
      expect(list.items().map((i) => i.id)).toEqual([...items(PAGE_SIZE).map((i) => i.id), 'older']);
      expect(list.hasMore()).toBeFalse();
    });

    it('ignores a page asked for before the list was restarted', () => {
      const late = new Subject<Item[]>();
      const fetch = jasmine.createSpy('fetch').and.returnValues(of(items(PAGE_SIZE)), late, of([{ id: 'fresh' }]));
      const list = new PagedList<Item>(fetch, failed);

      list.reload();
      list.loadMore();
      list.reload();
      late.next(items(5, 100));

      expect(list.items()).toEqual([{ id: 'fresh' }]);
      expect(list.busy()).toBeFalse();
    });

    it('reports a failed page and keeps what is shown', () => {
      const fetch = jasmine.createSpy('fetch').and.returnValues(of(items(PAGE_SIZE)), throwError(() => new Error('offline')));
      const list = new PagedList<Item>(fetch, failed);

      list.reload();
      list.loadMore();

      expect(failed).toHaveBeenCalledTimes(1);
      expect(list.items().length).toBe(PAGE_SIZE);
      expect(list.busy()).toBeFalse();
    });

    it('replaces one item by its id', () => {
      const list = new PagedList<{ id: string; title?: string }>(() => of(items(2)), failed);
      list.reload();

      list.replace({ id: 'i1', title: 'new' });

      expect(list.items()).toEqual([{ id: 'i0' }, { id: 'i1', title: 'new' }]);
    });
  });

  describe('fetchAll', () => {
    it('asks for page after page until one is short', () => {
      const fetch = jasmine
        .createSpy('fetch')
        .and.returnValues(of(items(MAX_PAGE_SIZE)), of(items(MAX_PAGE_SIZE, MAX_PAGE_SIZE)), of(items(1, 2 * MAX_PAGE_SIZE)));
      let all: Item[] = [];

      fetchAll<Item>(fetch).subscribe((result) => (all = result));

      expect(all.length).toBe(2 * MAX_PAGE_SIZE + 1);
      expect(fetch.calls.allArgs()).toEqual([
        [0, MAX_PAGE_SIZE],
        [MAX_PAGE_SIZE, MAX_PAGE_SIZE],
        [2 * MAX_PAGE_SIZE, MAX_PAGE_SIZE],
      ]);
    });
  });
});
