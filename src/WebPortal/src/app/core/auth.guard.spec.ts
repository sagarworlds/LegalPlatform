import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, provideRouter, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { fakeJwt, memoryStorage, userClaims } from '../testing/helpers';
import { authGuard, guestGuard, roleGuard } from './auth.guard';
import { SESSION_STORAGE } from './auth.service';

function run(guard: ReturnType<typeof roleGuard>, role: string | null, url = '/audit') {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(),
      provideHttpClientTesting(),
      { provide: SESSION_STORAGE, useValue: memoryStorage(role ? { 'lp.accessToken': fakeJwt(userClaims({ role })) } : {}) },
    ],
  });
  return TestBed.runInInjectionContext(() => guard({} as ActivatedRouteSnapshot, { url } as RouterStateSnapshot));
}

describe('route guards', () => {
  const urlOf = (result: unknown) => TestBed.inject(Router).serializeUrl(result as UrlTree);

  describe('authGuard', () => {
    it('lets a signed-in user through', () => {
      expect(run(authGuard, 'Attorney')).toBeTrue();
    });

    it('sends everyone else to sign-in, remembering where they were going', () => {
      expect(urlOf(run(authGuard, null, '/cases'))).toBe('/login?returnUrl=%2Fcases');
    });
  });

  describe('guestGuard', () => {
    it('shows the sign-in page to someone who is signed out', () => {
      expect(run(guestGuard, null)).toBeTrue();
    });

    it('sends someone who is already signed in to the dashboard', () => {
      expect(urlOf(run(guestGuard, 'Attorney'))).toBe('/dashboard');
    });
  });

  describe('roleGuard', () => {
    it('lets a user with one of the roles through', () => {
      expect(run(roleGuard('SystemAdmin', 'ComplianceOfficer'), 'ComplianceOfficer')).toBeTrue();
    });

    it('sends a user without them to the dashboard', () => {
      expect(urlOf(run(roleGuard('SystemAdmin'), 'Attorney'))).toBe('/dashboard');
    });

    it('refuses someone who is not signed in', () => {
      expect(urlOf(run(roleGuard('SystemAdmin'), null))).toBe('/notifications');
    });

    it('sends a client without them to the cases, since the dashboard would refuse them too', () => {
      expect(urlOf(run(roleGuard('SystemAdmin'), 'Client'))).toBe('/cases');
    });
  });
});
