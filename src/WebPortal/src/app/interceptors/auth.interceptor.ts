import { Injectable, inject } from '@angular/core';
import {
  HttpClient,
  HttpErrorResponse,
  HttpHandlerFn,
  HttpInterceptorFn,
  HttpRequest,
} from '@angular/common/http';
import {
  BehaviorSubject,
  Observable,
  Subject,
  catchError,
  filter,
  finalize,
  switchMap,
  take,
  throwError,
} from 'rxjs';
import { environment } from '../../environments/environment';

export const PORTAL_STORAGE_KEYS = {
  accessToken: 'lp_access_token',
  refreshToken: 'lp_refresh_token',
  userEmail: 'lp_user_email',
} as const;

interface RefreshResponse {
  accessToken: string;
  refreshToken?: string;
}

/**
 * Removes only Legal Platform portal keys (`lp_*`) from sessionStorage.
 */
export function clearPortalStorage(): void {
  const keysToRemove: string[] = [];
  for (let i = 0; i < sessionStorage.length; i++) {
    const key = sessionStorage.key(i);
    if (key && key.startsWith('lp_')) {
      keysToRemove.push(key);
    }
  }
  for (const key of keysToRemove) {
    sessionStorage.removeItem(key);
  }
}

/**
 * Coordinates single-flight refresh state and logout notifications across HTTP requests.
 */
@Injectable({
  providedIn: 'root',
})
export class AuthSessionService {
  isRefreshing = false;
  readonly refreshTokenSubject = new BehaviorSubject<string | null>(null);

  private readonly logoutSubject = new Subject<void>();
  readonly logout$ = this.logoutSubject.asObservable();

  private readonly tokenRefreshedSubject = new Subject<string>();
  readonly tokenRefreshed$ = this.tokenRefreshedSubject.asObservable();

  notifyLogout(): void {
    this.logoutSubject.next();
  }

  notifyTokenRefreshed(accessToken: string): void {
    this.tokenRefreshedSubject.next(accessToken);
  }
}

function isIdentityAuthEndpoint(url: string): boolean {
  return /\/api\/v1\/identity\/(login|register|refresh)(?:\?|$)/i.test(url);
}

function isApiCall(url: string): boolean {
  return url.startsWith(environment.gatewayUrl) || url.startsWith('/api/');
}

function withBearerToken(req: HttpRequest<unknown>, token: string): HttpRequest<unknown> {
  return req.clone({
    setHeaders: {
      Authorization: `Bearer ${token}`,
    },
  });
}

function handleUnauthorized(
  req: HttpRequest<unknown>,
  next: HttpHandlerFn,
  originalError: HttpErrorResponse,
  http: HttpClient,
  authSession: AuthSessionService
): Observable<any> {
  if (!authSession.isRefreshing) {
    const refreshToken = sessionStorage.getItem(PORTAL_STORAGE_KEYS.refreshToken);
    if (!refreshToken) {
      clearPortalStorage();
      authSession.notifyLogout();
      return throwError(() => originalError);
    }

    authSession.isRefreshing = true;
    authSession.refreshTokenSubject.next(null);

    const accessToken = sessionStorage.getItem(PORTAL_STORAGE_KEYS.accessToken) || '';
    let refreshSettled = false;

    return http
      .post<RefreshResponse>(`${environment.gatewayUrl}/api/v1/identity/refresh`, {
        accessToken,
        refreshToken,
      })
      .pipe(
        switchMap((res) => {
          refreshSettled = true;
          if (!res?.accessToken) {
            throw originalError;
          }

          sessionStorage.setItem(PORTAL_STORAGE_KEYS.accessToken, res.accessToken);
          if (res.refreshToken) {
            sessionStorage.setItem(PORTAL_STORAGE_KEYS.refreshToken, res.refreshToken);
          }

          authSession.isRefreshing = false;
          authSession.refreshTokenSubject.next(res.accessToken);
          authSession.notifyTokenRefreshed(res.accessToken);

          return next(withBearerToken(req, res.accessToken));
        }),
        catchError((refreshErr) => {
          refreshSettled = true;
          authSession.isRefreshing = false;
          authSession.refreshTokenSubject.next('');
          clearPortalStorage();
          authSession.notifyLogout();
          return throwError(() => refreshErr);
        }),
        finalize(() => {
          if (!refreshSettled) {
            authSession.isRefreshing = false;
            authSession.refreshTokenSubject.next('');
          }
        })
      );
  }

  return authSession.refreshTokenSubject.pipe(
    filter((token): token is string => token !== null),
    take(1),
    switchMap((token) => {
      if (!token) {
        return throwError(() => originalError);
      }
      return next(withBearerToken(req, token));
    })
  );
}

/**
 * Attaches bearer tokens to outgoing gateway API requests and performs single-flight token refresh on 401.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const http = inject(HttpClient);
  const authSession = inject(AuthSessionService);

  const shouldAttachAuth = isApiCall(req.url) && !isIdentityAuthEndpoint(req.url);
  const accessToken = sessionStorage.getItem(PORTAL_STORAGE_KEYS.accessToken);

  const outgoingReq =
    shouldAttachAuth && accessToken ? withBearerToken(req, accessToken) : req;

  return next(outgoingReq).pipe(
    catchError((error: unknown) => {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        shouldAttachAuth
      ) {
        return handleUnauthorized(req, next, error, http, authSession);
      }
      return throwError(() => error);
    })
  );
};
