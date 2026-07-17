import { inject } from '@angular/core';
import { ActivatedRouteSnapshot, ResolveFn } from '@angular/router';

import { CatalogApi, RouteDetail, RouteSummary } from './catalog-api';

/**
 * Resolves the published route list before activation so the list and the
 * home page render their content on the server (search engines see real
 * markup). A catalog outage degrades to an empty list rather than a failed
 * navigation.
 */
export const routesResolver: ResolveFn<RouteSummary[]> = async (
  snapshot: ActivatedRouteSnapshot,
) => {
  const tag = snapshot.queryParamMap.get('tag') ?? undefined;
  try {
    return await inject(CatalogApi).routes(tag);
  } catch {
    return [];
  }
};

/**
 * Resolves a single published route by slug. A missing or unpublished slug
 * resolves to null so the detail page can render a not-found state instead of
 * failing navigation; other errors also fall through to null.
 */
export const routeDetailResolver: ResolveFn<RouteDetail | null> = async (
  snapshot: ActivatedRouteSnapshot,
) => {
  const slug = snapshot.paramMap.get('slug');
  if (!slug) {
    return null;
  }
  try {
    return await inject(CatalogApi).route(slug);
  } catch {
    return null;
  }
};
