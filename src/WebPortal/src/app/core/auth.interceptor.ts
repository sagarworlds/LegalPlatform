import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, switchMap, throwError } from 'rxjs';
import { GATEWAY_URL } from './api/api-config';
import { AuthService, LOGIN_PATH, REFRESH_PATH } from './auth.service';

const isAuthEndpoint = (url: string) => url.endsWith(LOGIN_PATH) || url.endsWith(REFRESH_PATH);

/**
 * Adds the access token to calls to the gateway. When one fails with 401 it refreshes the token and repeats the call once;
 * if the refresh fails the session is over and the user is sent to the sign-in page. The repeated call is not itself
 * retried, so a service that keeps answering 401 cannot cause a loop.
 */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const gatewayUrl = inject(GATEWAY_URL);

  if (!request.url.startsWith(gatewayUrl) || isAuthEndpoint(request.url)) {
    return next(request);
  }

  const withToken = (token: string | null): HttpRequest<unknown> =>
    token ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : request;

  return next(withToken(auth.accessToken())).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) {
        return throwError(() => error);
      }

      return auth.refresh().pipe(
        catchError(() => {
          auth.logout();
          void router.navigate(['/login']);
          return throwError(() => error);
        }),
        switchMap((token) => next(withToken(token))),
      );
    }),
  );
};
