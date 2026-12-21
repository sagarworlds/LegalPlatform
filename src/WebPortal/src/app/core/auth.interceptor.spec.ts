import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { fakeJwt, memoryStorage, userClaims } from '../testing/helpers';
import { GATEWAY_URL } from './api/api-config';
import { authInterceptor } from './auth.interceptor';
import { AuthService, SESSION_STORAGE } from './auth.service';

const GATEWAY = 'http://gateway.test';
const exp = () => Math.floor(Date.now() / 1000) + 3600;
const OLD = fakeJwt(userClaims({ exp: exp(), jti: 'old' }));
const NEW = fakeJwt(userClaims({ exp: exp(), jti: 'new' }));

function setup(signedIn = true) {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(withInterceptors([authInterceptor])),
      provideHttpClientTesting(),
      provideRouter([]),
      { provide: GATEWAY_URL, useValue: GATEWAY },
      { provide: SESSION_STORAGE, useValue: memoryStorage(signedIn ? { 'lp.accessToken': OLD, 'lp.refreshToken': 'r1' } : {}) },
    ],
  });
  const router = TestBed.inject(Router);
  spyOn(router, 'navigate').and.resolveTo(true);
  return { http: TestBed.inject(HttpClient), controller: TestBed.inject(HttpTestingController), auth: TestBed.inject(AuthService), router };
}

describe('authInterceptor', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('adds the access token to calls to the gateway', () => {
    const { http, controller } = setup();

    http.get(`${GATEWAY}/api/v1/cases`).subscribe();

    expect(controller.expectOne(`${GATEWAY}/api/v1/cases`).request.headers.get('Authorization')).toBe(`Bearer ${OLD}`);
  });

  it('sends no Authorization header when nobody is signed in', () => {
    const { http, controller } = setup(false);

    http.get(`${GATEWAY}/api/v1/cases`).subscribe({ error: () => undefined });

    expect(controller.expectOne(`${GATEWAY}/api/v1/cases`).request.headers.has('Authorization')).toBeFalse();
  });

  it('never sends the token anywhere but the gateway', () => {
    const { http, controller } = setup();

    http.get('https://elsewhere.example/api').subscribe();

    expect(controller.expectOne('https://elsewhere.example/api').request.headers.has('Authorization')).toBeFalse();
  });

  it('does not attach a token to sign-in and refresh calls', () => {
    const { http, controller } = setup();

    http.post(`${GATEWAY}/api/v1/identity/login`, {}).subscribe({ error: () => undefined });
    http.post(`${GATEWAY}/api/v1/identity/refresh`, {}).subscribe({ error: () => undefined });

    expect(controller.expectOne(`${GATEWAY}/api/v1/identity/login`).request.headers.has('Authorization')).toBeFalse();
    expect(controller.expectOne(`${GATEWAY}/api/v1/identity/refresh`).request.headers.has('Authorization')).toBeFalse();
  });

  it('refreshes the token after a 401 and repeats the call once with the new token', () => {
    const { http, controller } = setup();
    let body: unknown;

    http.get(`${GATEWAY}/api/v1/cases`).subscribe((b) => (body = b));
    controller.expectOne(`${GATEWAY}/api/v1/cases`).flush(null, { status: 401, statusText: 'Unauthorized' });
    controller.expectOne(`${GATEWAY}/api/v1/identity/refresh`).flush({ accessToken: NEW, refreshToken: 'r2', expiration: '' });
    const retry = controller.expectOne(`${GATEWAY}/api/v1/cases`);
    expect(retry.request.headers.get('Authorization')).toBe(`Bearer ${NEW}`);
    retry.flush(['ok']);

    expect(body).toEqual(['ok']);
  });

  it('refreshes only once when several calls fail at the same time', () => {
    const { http, controller } = setup();

    const bodies: unknown[] = [];

    http.get(`${GATEWAY}/api/v1/cases`).subscribe((b) => bodies.push(b));
    http.get(`${GATEWAY}/api/v1/documents`).subscribe((b) => bodies.push(b));
    controller.expectOne(`${GATEWAY}/api/v1/cases`).flush(null, { status: 401, statusText: 'Unauthorized' });
    controller.expectOne(`${GATEWAY}/api/v1/documents`).flush(null, { status: 401, statusText: 'Unauthorized' });
    // expectOne fails if a second refresh request was made.
    controller.expectOne(`${GATEWAY}/api/v1/identity/refresh`).flush({ accessToken: NEW, refreshToken: 'r2', expiration: '' });

    const retriedCases = controller.expectOne(`${GATEWAY}/api/v1/cases`);
    const retriedDocuments = controller.expectOne(`${GATEWAY}/api/v1/documents`);
    expect(retriedCases.request.headers.get('Authorization')).toBe(`Bearer ${NEW}`);
    expect(retriedDocuments.request.headers.get('Authorization')).toBe(`Bearer ${NEW}`);
    retriedCases.flush(['c']);
    retriedDocuments.flush(['d']);
    expect(bodies).toEqual([['c'], ['d']]);
  });

  it('ends the session and goes to sign-in when the refresh fails', () => {
    const { http, controller, auth, router } = setup();
    let status = 0;

    http.get(`${GATEWAY}/api/v1/cases`).subscribe({ error: (e) => (status = e.status) });
    controller.expectOne(`${GATEWAY}/api/v1/cases`).flush(null, { status: 401, statusText: 'Unauthorized' });
    controller.expectOne(`${GATEWAY}/api/v1/identity/refresh`).flush({ message: 'expired' }, { status: 400, statusText: 'Bad Request' });

    expect(status).toBe(401);
    expect(auth.isAuthenticated()).toBeFalse();
    expect(router.navigate).toHaveBeenCalledWith(['/login']);
  });

  it('does not retry again when the repeated call is also refused', () => {
    const { http, controller } = setup();
    let status = 0;

    http.get(`${GATEWAY}/api/v1/cases`).subscribe({ error: (e) => (status = e.status) });
    controller.expectOne(`${GATEWAY}/api/v1/cases`).flush(null, { status: 401, statusText: 'Unauthorized' });
    controller.expectOne(`${GATEWAY}/api/v1/identity/refresh`).flush({ accessToken: NEW, refreshToken: 'r2', expiration: '' });
    controller.expectOne(`${GATEWAY}/api/v1/cases`).flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(status).toBe(401);
    controller.expectNone(`${GATEWAY}/api/v1/identity/refresh`);
  });

  it('passes other failures through untouched, without refreshing', () => {
    const { http, controller } = setup();
    const statuses: number[] = [];

    for (const status of [400, 403, 404, 500]) {
      http.get(`${GATEWAY}/api/v1/x${status}`).subscribe({ error: (e) => statuses.push(e.status) });
      controller.expectOne(`${GATEWAY}/api/v1/x${status}`).flush(null, { status, statusText: 'Error' });
    }

    expect(statuses).toEqual([400, 403, 404, 500]);
    controller.expectNone(`${GATEWAY}/api/v1/identity/refresh`);
  });
});
