import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { fakeJwt, memoryStorage, userClaims } from '../testing/helpers';
import { GATEWAY_URL } from './api/api-config';
import { AuthService, SESSION_STORAGE } from './auth.service';

const GATEWAY = 'http://gateway.test';
const future = () => Math.floor(Date.now() / 1000) + 3600;
const past = () => Math.floor(Date.now() / 1000) - 3600;

function setup(storage: Storage = memoryStorage()) {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      { provide: SESSION_STORAGE, useValue: storage },
      { provide: GATEWAY_URL, useValue: GATEWAY },
    ],
  });
  return { auth: TestBed.inject(AuthService), http: TestBed.inject(HttpTestingController), storage };
}

describe('AuthService', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  describe('login', () => {
    it('posts the credentials, keeps the tokens and exposes the user and roles from the token', () => {
      const { auth, http, storage } = setup();
      const token = fakeJwt(userClaims({ role: ['Attorney', 'Paralegal'] }));
      let signedIn: unknown;

      auth.login('jane@firm.com', 'secret1').subscribe((user) => (signedIn = user));
      const request = http.expectOne(`${GATEWAY}/api/v1/identity/login`);
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toEqual({ email: 'jane@firm.com', password: 'secret1' });
      request.flush({ accessToken: token, refreshToken: 'r1', expiration: '' });

      expect(auth.isAuthenticated()).toBeTrue();
      expect(auth.user()?.roles).toEqual(['Attorney', 'Paralegal']);
      expect(auth.accessToken()).toBe(token);
      expect(storage.getItem('lp.refreshToken')).toBe('r1');
      expect((signedIn as { email: string }).email).toBe('jane@firm.com');
    });

    it('stays signed out when the credentials are rejected', () => {
      const { auth, http } = setup();
      let status = 0;

      auth.login('jane@firm.com', 'wrong').subscribe({ error: (e) => (status = e.status) });
      http.expectOne(`${GATEWAY}/api/v1/identity/login`).flush(null, { status: 401, statusText: 'Unauthorized' });

      expect(status).toBe(401);
      expect(auth.isAuthenticated()).toBeFalse();
      expect(auth.accessToken()).toBeNull();
    });

    it('refuses a token it cannot read instead of pretending to be signed in', () => {
      const { auth, http } = setup();
      let message = '';

      auth.login('a@b.c', 'x').subscribe({ error: (e: Error) => (message = e.message) });
      http.expectOne(`${GATEWAY}/api/v1/identity/login`).flush({ accessToken: 'garbage', refreshToken: 'r', expiration: '' });

      expect(message).toContain('could not read');
      expect(auth.isAuthenticated()).toBeFalse();
    });
  });

  describe('logout', () => {
    it('forgets the session', () => {
      const { auth, storage } = setup(
        memoryStorage({ 'lp.accessToken': fakeJwt(userClaims({ exp: future() })), 'lp.refreshToken': 'r' }),
      );
      expect(auth.isAuthenticated()).toBeTrue();

      auth.logout();

      expect(auth.isAuthenticated()).toBeFalse();
      expect(storage.getItem('lp.accessToken')).toBeNull();
      expect(storage.getItem('lp.refreshToken')).toBeNull();
    });
  });

  describe('restoring a session after a page reload', () => {
    it('resumes a session whose token is still valid', () => {
      const { auth } = setup(memoryStorage({ 'lp.accessToken': fakeJwt(userClaims({ exp: future() })) }));

      expect(auth.user()?.displayName).toBe('Jane Doe');
    });

    it('resumes an expired token when a refresh token can renew it', () => {
      const { auth } = setup(memoryStorage({ 'lp.accessToken': fakeJwt(userClaims({ exp: past() })), 'lp.refreshToken': 'r' }));

      expect(auth.isAuthenticated()).toBeTrue();
    });

    it('drops an expired token that cannot be renewed', () => {
      const { auth, storage } = setup(memoryStorage({ 'lp.accessToken': fakeJwt(userClaims({ exp: past() })) }));

      expect(auth.isAuthenticated()).toBeFalse();
      expect(storage.getItem('lp.accessToken')).toBeNull();
    });

    it('ignores garbage in storage', () => {
      const { auth } = setup(memoryStorage({ 'lp.accessToken': 'garbage', 'lp.refreshToken': 'r' }));

      expect(auth.isAuthenticated()).toBeFalse();
    });
  });

  describe('refresh', () => {
    const signedIn = () =>
      setup(memoryStorage({ 'lp.accessToken': fakeJwt(userClaims({ exp: past() })), 'lp.refreshToken': 'old-refresh' }));

    it('exchanges both tokens for new ones and stores them', () => {
      const { auth, http, storage } = signedIn();
      const newToken = fakeJwt(userClaims({ exp: future(), role: 'SystemAdmin' }));
      let result = '';

      auth.refresh().subscribe((token) => (result = token));
      const request = http.expectOne(`${GATEWAY}/api/v1/identity/refresh`);
      expect(request.request.body.refreshToken).toBe('old-refresh');
      expect(request.request.body.accessToken).toBeTruthy();
      request.flush({ accessToken: newToken, refreshToken: 'new-refresh', expiration: '' });

      expect(result).toBe(newToken);
      expect(storage.getItem('lp.refreshToken')).toBe('new-refresh');
      expect(auth.user()?.roles).toEqual(['SystemAdmin']);
    });

    it('shares one request between callers that refresh at the same time', () => {
      const { auth, http } = signedIn();
      const results: string[] = [];

      auth.refresh().subscribe((t) => results.push(t));
      auth.refresh().subscribe((t) => results.push(t));
      const token = fakeJwt(userClaims({ exp: future() }));
      http.expectOne(`${GATEWAY}/api/v1/identity/refresh`).flush({ accessToken: token, refreshToken: 'n', expiration: '' });

      expect(results).toEqual([token, token]);
    });

    it('can refresh again after the first refresh finished', () => {
      const { auth, http } = signedIn();
      let refreshes = 0;
      const flushOnce = () => {
        auth.refresh().subscribe(() => refreshes++);
        http.expectOne(`${GATEWAY}/api/v1/identity/refresh`).flush({ accessToken: fakeJwt(userClaims({ exp: future() })), refreshToken: 'n', expiration: '' });
      };

      flushOnce();
      flushOnce();

      expect(refreshes).toBe(2);
    });

    it('fails without a request when there is no session', () => {
      const { auth, http } = setup();
      let failed = false;

      auth.refresh().subscribe({ error: () => (failed = true) });

      expect(failed).toBeTrue();
      http.expectNone(`${GATEWAY}/api/v1/identity/refresh`);
    });
  });

  describe('hasAnyRole', () => {
    it('is true when the user holds any of the roles', () => {
      const { auth } = setup(memoryStorage({ 'lp.accessToken': fakeJwt(userClaims({ role: ['Attorney', 'Paralegal'] })) }));

      expect(auth.hasAnyRole(['SystemAdmin', 'Paralegal'])).toBeTrue();
      expect(auth.hasAnyRole(['SystemAdmin'])).toBeFalse();
      expect(auth.hasAnyRole([])).toBeFalse();
    });

    it('is false when nobody is signed in', () => {
      expect(setup().auth.hasAnyRole(['Attorney'])).toBeFalse();
    });
  });
});
