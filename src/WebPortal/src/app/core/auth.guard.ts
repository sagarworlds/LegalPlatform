import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { homePath } from './navigation';

/** Lets signed-in users through; everyone else goes to the sign-in page and back to where they were headed afterwards. */
export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.isAuthenticated() ? true : router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
};

/** For the sign-in page: someone who is already signed in has no reason to see it. */
export const guestGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.isAuthenticated() ? router.createUrlTree([homePath(auth)]) : true;
};

/** Requires one of the roles. The services enforce this too; the guard only avoids showing a page that would be refused. */
export const roleGuard =
  (...roles: readonly string[]): CanActivateFn =>
  () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    return auth.hasAnyRole(roles) ? true : router.createUrlTree([homePath(auth)]);
  };
