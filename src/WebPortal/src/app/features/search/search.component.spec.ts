import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { SearchApi } from '../../core/api/search.api';
import { AuthService } from '../../core/auth.service';
import { aSearchItem, aUser, authFor } from '../../testing/fixtures';
import { all, click, settle, setValue, text } from '../../testing/helpers';
import { SearchComponent } from './search.component';

describe('SearchComponent', () => {
  let fixture: ComponentFixture<SearchComponent>;
  let api: jasmine.SpyObj<SearchApi>;

  async function create(role = 'Attorney') {
    api = jasmine.createSpyObj<SearchApi>('SearchApi', ['search']);
    TestBed.configureTestingModule({
      imports: [SearchComponent],
      providers: [
        { provide: SearchApi, useValue: api },
        { provide: AuthService, useValue: authFor(aUser({ roles: [role] })) },
      ],
    });
    fixture = TestBed.createComponent(SearchComponent);
    await settle(fixture);
  }

  const submit = () => (fixture.nativeElement.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
  const items = (count: number, prefix = 'r') => Array.from({ length: count }, (_, i) => aSearchItem({ id: `${prefix}${i}`, title: `${prefix} result ${i}` }));

  const typeChoices = () => all(fixture, '#search-type option').map((o) => o.textContent?.trim());

  it('offers every type to someone who may open workflows', async () => {
    await create('ComplianceOfficer');

    expect(typeChoices()).toEqual(['All types', 'Cases', 'Documents', 'Workflows']);
  });

  it('does not offer workflows to a client', async () => {
    await create('Client');

    expect(typeChoices()).toEqual(['All types', 'Cases', 'Documents']);
  });

  it('asks for text instead of searching for nothing', async () => {
    await create();
    await setValue(fixture, '#search-text', '   ');

    submit();
    fixture.detectChanges();

    expect(api.search).not.toHaveBeenCalled();
    expect(text(fixture, '[role=alert]')).toContain('Enter something to search for.');
  });

  it('searches all types by default and shows the hits', async () => {
    await create();
    api.search.and.returnValue(of([aSearchItem(), aSearchItem({ id: 'doc-1', title: 'NDA', type: 'Document' })]));
    await setValue(fixture, '#search-text', ' contract ');

    submit();
    fixture.detectChanges();

    expect(api.search).toHaveBeenCalledOnceWith('contract', { type: undefined, from: 0, size: 20 });
    expect(all(fixture, '[data-testid=result]').length).toBe(2);
    expect(text(fixture)).toContain('Acme v. Roadrunner');
  });

  it('limits the search to the chosen type', async () => {
    await create();
    api.search.and.returnValue(of([]));
    await setValue(fixture, '#search-text', 'lease');
    await setValue(fixture, '#search-type', 'Document');

    submit();

    expect(api.search).toHaveBeenCalledWith('lease', { type: 'Document', from: 0, size: 20 });
  });

  it('says when nothing matched, only after a search was made', async () => {
    await create();
    expect(fixture.nativeElement.querySelector('[data-testid=no-results]')).toBeNull();
    api.search.and.returnValue(of([]));
    await setValue(fixture, '#search-text', 'zzz');

    submit();
    fixture.detectChanges();

    expect(text(fixture, '[data-testid=no-results]')).toBe('No matches found.');
  });

  describe('paging', () => {
    it('offers "Load more" after a full page and appends the next page', async () => {
      await create();
      api.search.and.returnValues(of(items(20, 'a')), of(items(3, 'b')));
      await setValue(fixture, '#search-text', 'contract');

      submit();
      fixture.detectChanges();
      expect(all(fixture, '[data-testid=result]').length).toBe(20);

      click(fixture, 'button.btn-secondary');

      expect(api.search.calls.mostRecent().args).toEqual(['contract', { type: undefined, from: 20, size: 20 }]);
      expect(all(fixture, '[data-testid=result]').length).toBe(23);
      expect(text(fixture)).not.toContain('Load more');
    });

    it('does not offer "Load more" after a short page', async () => {
      await create();
      api.search.and.returnValue(of(items(5)));
      await setValue(fixture, '#search-text', 'contract');

      submit();
      fixture.detectChanges();

      expect(text(fixture)).not.toContain('Load more');
    });

    it('continues the search that is shown, even if the form was edited afterwards', async () => {
      await create();
      api.search.and.returnValues(of(items(20)), of([]));
      await setValue(fixture, '#search-text', 'contract');
      submit();
      fixture.detectChanges();
      await setValue(fixture, '#search-text', 'something else');

      click(fixture, 'button.btn-secondary');

      expect(api.search.calls.mostRecent().args[0]).toBe('contract');
    });

    it('starts again from the first page for a new search', async () => {
      await create();
      api.search.and.returnValues(of(items(20, 'a')), of(items(2, 'n')));
      await setValue(fixture, '#search-text', 'first');
      submit();
      fixture.detectChanges();
      await setValue(fixture, '#search-text', 'second');

      submit();
      fixture.detectChanges();

      expect(api.search.calls.mostRecent().args).toEqual(['second', { type: undefined, from: 0, size: 20 }]);
      expect(all(fixture, '[data-testid=result]').length).toBe(2);
    });
  });

  it('reports an unavailable search service and keeps the form usable', async () => {
    await create();
    api.search.and.returnValue(throwError(() => new HttpErrorResponse({ status: 503, error: { detail: 'Please try again shortly.' } })));
    await setValue(fixture, '#search-text', 'contract');

    submit();
    fixture.detectChanges();

    expect(text(fixture, '[role=alert]')).toContain('Please try again shortly.');
    expect((fixture.nativeElement.querySelector('button[type=submit]') as HTMLButtonElement).disabled).toBeFalse();
  });
});
