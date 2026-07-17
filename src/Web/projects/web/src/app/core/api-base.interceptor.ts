import { HttpInterceptorFn } from '@angular/common/http';
import { InjectionToken, PLATFORM_ID, inject } from '@angular/core';
import { isPlatformServer } from '@angular/common';

/**
 * Absolute origin of the API as seen from the render server (e.g. the internal
 * container address). Only consumed while rendering on the server; the browser
 * calls the API on its own origin with relative paths.
 */
export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL');

/**
 * During server rendering, relative `/api` paths have no origin to resolve
 * against, so requests made while rendering are rewritten to the configured
 * absolute API base. In the browser the request is left untouched and resolves
 * against the page origin (same-origin in production, dev-proxied locally).
 */
export const apiBaseInterceptor: HttpInterceptorFn = (req, next) => {
  if (isPlatformServer(inject(PLATFORM_ID)) && req.url.startsWith('/api')) {
    const base = inject(API_BASE_URL, { optional: true });
    if (base) {
      return next(req.clone({ url: `${base}${req.url}` }));
    }
  }
  return next(req);
};
