import {
  HttpErrorResponse,
  HttpHandlerFn,
  HttpInterceptorFn,
  HttpRequest,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { from, switchMap, throwError } from 'rxjs';
import { catchError } from 'rxjs/operators';

import { AuthService } from './auth';

/** Requests whose 401 means "wrong credentials / no session", never "stale token". */
const SESSION_ENDPOINTS = /\/api\/v1\/auth\/(login|refresh|logout)$/;

/**
 * Attaches the in-memory access token to API calls and transparently retries a
 * request exactly once after a refresh when the token has expired mid-session.
 */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const auth = inject(AuthService);

  return next(withToken(request, auth.token)).pipe(
    catchError((error: unknown) => {
      const staleToken =
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        request.url.startsWith('/api/') &&
        !SESSION_ENDPOINTS.test(request.url);
      if (!staleToken) {
        return throwError(() => error);
      }

      return from(auth.refresh()).pipe(
        switchMap((refreshed) => {
          if (!refreshed || !auth.token) {
            return throwError(() => error);
          }
          return next(withToken(request, auth.token));
        }),
      );
    }),
  );
};

function withToken(request: HttpRequest<unknown>, token: string | null): HttpRequest<unknown> {
  if (!token || !request.url.startsWith('/api/')) {
    return request;
  }
  return request.clone({ setHeaders: { Authorization: `Bearer ${token}` } });
}
