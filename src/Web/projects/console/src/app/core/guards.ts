import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

import { AuthService } from './auth';

/** Admin workspace gate: restores the session if possible, otherwise sends to login. */
export const adminGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);

  await auth.ensureSession();
  if (auth.isAdmin()) {
    return true;
  }

  if (auth.isDriver()) {
    return router.createUrlTree(['/driver/trips']);
  }

  return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
};

/** Driver workspace gate: keeps admin and unauthenticated sessions in their own surfaces. */
export const driverGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);

  await auth.ensureSession();
  if (auth.isDriver()) {
    return true;
  }

  if (auth.isAdmin()) {
    return router.createUrlTree(['/']);
  }

  return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
};

/** Keeps signed-in users out of the login screen. */
export const loginPageGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  await auth.ensureSession();
  return auth.user() === null ? true : router.createUrlTree([auth.homeUrl()]);
};

/**
 * Holding page for a signed-in account with no console role — a driver who has
 * registered but not yet been linked by an admin. Sends privileged accounts on
 * to their workspace and unauthenticated visitors to login, so no role loops.
 */
export const pendingGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  await auth.ensureSession();
  if (auth.isAdmin()) {
    return router.createUrlTree(['/']);
  }
  if (auth.isDriver()) {
    return router.createUrlTree(['/driver/trips']);
  }
  return auth.user() !== null ? true : router.createUrlTree(['/login']);
};
