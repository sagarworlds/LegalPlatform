import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, InjectionToken, signal } from '@angular/core';
import { finalize, map, Observable, shareReplay, throwError } from 'rxjs';
import { apiUrl, GATEWAY_URL } from './api/api-config';
import { decodeJwt, isExpired, toCurrentUser } from './jwt';
import { AuthResponse, CurrentUser } from './models';

/**
 * Where the session is kept. sessionStorage rather than localStorage: the tokens are gone when the tab closes, which narrows
 * the window in which a script injected into the page could read them. (Any browser-held token is readable by such a script;
 * the stronger fix is an HttpOnly cookie issued by a back end for the portal.)
 */
export const SESSION_STORAGE = new InjectionToken<Storage>('SESSION_STORAGE', {
  providedIn: 'root',
  factory: () => sessionStorage,
});

const ACCESS_TOKEN_KEY = 'lp.accessToken';
const REFRESH_TOKEN_KEY = 'lp.refreshToken';

export const LOGIN_PATH = '/api/v1/identity/login';
export const REFRESH_PATH = '/api/v1/identity/refresh';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly storage = inject(SESSION_STORAGE);
  private readonly gatewayUrl = inject(GATEWAY_URL);

  private readonly currentUser = signal<CurrentUser | null>(null);
  private refreshInFlight: Observable<string> | null = null;

  /** The signed-in user, derived from the claims of the access token. */
  readonly user = this.currentUser.asReadonly();
  readonly isAuthenticated = computed(() => this.currentUser() !== null);

  constructor() {
    this.restoreSession();
  }

  login(email: string, password: string): Observable<CurrentUser> {
    return this.http
      .post<AuthResponse>(apiUrl(this.gatewayUrl, LOGIN_PATH), { email, password })
      .pipe(map((response) => this.startSession(response)));
  }

  /**
   * Exchanges the refresh token for a new access token. Concurrent callers (several requests failing with 401 at once)
   * share one request, because each refresh rotates the refresh token and a second call would present a stale one.
   */
  refresh(): Observable<string> {
    if (this.refreshInFlight) {
      return this.refreshInFlight;
    }

    const accessToken = this.accessToken();
    const refreshToken = this.storage.getItem(REFRESH_TOKEN_KEY);
    if (!accessToken || !refreshToken) {
      return throwError(() => new Error('There is no session to refresh.'));
    }

    this.refreshInFlight = this.http
      .post<AuthResponse>(apiUrl(this.gatewayUrl, REFRESH_PATH), { accessToken, refreshToken })
      .pipe(
        map((response) => {
          this.startSession(response);
          return response.accessToken;
        }),
        finalize(() => (this.refreshInFlight = null)),
        shareReplay({ bufferSize: 1, refCount: false }),
      );

    return this.refreshInFlight;
  }

  logout(): void {
    this.storage.removeItem(ACCESS_TOKEN_KEY);
    this.storage.removeItem(REFRESH_TOKEN_KEY);
    this.currentUser.set(null);
    this.refreshInFlight = null;
  }

  accessToken(): string | null {
    return this.storage.getItem(ACCESS_TOKEN_KEY);
  }

  hasAnyRole(roles: readonly string[]): boolean {
    const user = this.currentUser();
    return !!user && roles.some((role) => user.roles.includes(role));
  }

  private startSession(response: AuthResponse): CurrentUser {
    const payload = decodeJwt(response.accessToken);
    const user = payload ? toCurrentUser(payload) : null;
    if (!user) {
      this.logout();
      throw new Error('The server returned an access token the portal could not read.');
    }

    this.storage.setItem(ACCESS_TOKEN_KEY, response.accessToken);
    this.storage.setItem(REFRESH_TOKEN_KEY, response.refreshToken);
    this.currentUser.set(user);
    return user;
  }

  /** Picks the session back up after a page reload, as long as it is still usable. */
  private restoreSession(): void {
    const token = this.accessToken();
    const payload = token ? decodeJwt(token) : null;
    const user = payload ? toCurrentUser(payload) : null;

    // An expired access token is still usable when a refresh token exists: the first request will fail with 401 and refresh it.
    const usable = !!payload && (!isExpired(payload, 0) || !!this.storage.getItem(REFRESH_TOKEN_KEY));
    if (user && usable) {
      this.currentUser.set(user);
    } else {
      this.logout();
    }
  }
}
