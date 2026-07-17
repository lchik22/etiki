import { RESPONSE_INIT, inject } from '@angular/core';

/**
 * Makes the server answer 404 for a page that resolved nothing.
 *
 * Pages that look their subject up by slug have already matched a route, so
 * without this the server would answer 200 with not-found text: search engines
 * read that as a real page, and monitoring cannot tell a missing subject from a
 * served one. Call this from the branch that renders not-found, so the status
 * follows the decision rather than the route.
 *
 * Must be called from an injection context. In the browser there is no response
 * to alter and this does nothing.
 */
export function markNotFound(): void {
  const responseInit = inject(RESPONSE_INIT, { optional: true });
  if (responseInit) {
    responseInit.status = 404;
  }
}
