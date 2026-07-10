import { RenderMode, ServerRoute } from '@angular/ssr';

export const serverRoutes: ServerRoute[] = [
  {
    // Render at request time: page content will come from the database, so
    // build-time prerendering would serve stale pages.
    path: '**',
    renderMode: RenderMode.Server,
  },
];
