import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from './app.routes';
import { SESSION_STORAGE } from './core/auth.service';
import { fakeJwt, memoryStorage, userClaims } from './testing/helpers';

/** The real route table with the real guards: who may open which page. */
describe('routes', () => {
  async function navigate(url: string, role: string | null): Promise<string> {
    const token = role ? fakeJwt(userClaims({ role })) : null;
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: SESSION_STORAGE, useValue: memoryStorage(token ? { 'lp.accessToken': token } : {}) },
      ],
    });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url);
    TestBed.inject(HttpTestingController).match(() => true);
    return TestBed.inject(Router).url;
  }

  for (const page of ['/dashboard', '/cases', '/documents', '/workflows', '/workflows/templates', '/search', '/notifications', '/audit']) {
    it(`sends a signed-out visitor from ${page} to sign-in, remembering the page`, async () => {
      expect(await navigate(page, null)).toBe(`/login?returnUrl=${encodeURIComponent(page)}`);
    });
  }

  it('opens a page for a signed-in user', async () => {
    expect(await navigate('/cases', 'Attorney')).toBe('/cases');
  });

  it('sends the root to the dashboard', async () => {
    expect(await navigate('/', 'Attorney')).toBe('/dashboard');
  });

  it('sends an unknown address to the dashboard', async () => {
    expect(await navigate('/nowhere/at/all', 'Attorney')).toBe('/dashboard');
  });

  it('does not show the sign-in page to someone who is already signed in', async () => {
    expect(await navigate('/login', 'Attorney')).toBe('/dashboard');
  });

  describe('the audit trail', () => {
    for (const role of ['SystemAdmin', 'ComplianceOfficer', 'SecurityAuditor', 'OrganizationAdmin']) {
      it(`opens for ${role}`, async () => {
        expect(await navigate('/audit', role)).toBe('/audit');
      });
    }

    const home: Record<string, string> = { Attorney: '/dashboard', Paralegal: '/dashboard', Client: '/cases', User: '/notifications' };

    for (const [role, landing] of Object.entries(home)) {
      it(`is closed to ${role}, who lands on ${landing}`, async () => {
        expect(await navigate('/audit', role)).toBe(landing);
      });
    }
  });

  describe('a role that cannot open a page lands where it can, instead of going round in circles', () => {
    const closed: [role: string, page: string, landing: string][] = [
      ['Client', '/', '/cases'],
      ['Client', '/dashboard', '/cases'],
      ['Client', '/workflows', '/cases'],
      ['Client', '/workflows/templates', '/cases'],
      ['SecurityAuditor', '/', '/audit'],
      ['SecurityAuditor', '/cases', '/audit'],
      ['User', '/', '/notifications'],
      ['User', '/documents', '/notifications'],
      ['User', '/search', '/notifications'],
      ['User', '/login', '/notifications'],
    ];

    for (const [role, page, landing] of closed) {
      it(`sends ${role} from ${page} to ${landing}`, async () => {
        expect(await navigate(page, role)).toBe(landing);
      });
    }
  });
});
